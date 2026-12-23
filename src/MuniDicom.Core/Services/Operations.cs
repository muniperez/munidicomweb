using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;

namespace MuniDicom.Core.Services;

public static class OperationStatuses
{
    public const string NotStarted = "notStarted";
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";

    public static bool IsInProgress(string status) => status is NotStarted or Running;
}

public static class OperationTypes
{
    public const string Update = "update";
    public const string Reindex = "reindex";
}

/// <summary>Executes one long-running operation type in the background.</summary>
public interface IOperationHandler
{
    string Type { get; }

    /// <summary>Runs the operation and returns (succeeded, results JSON, resources).</summary>
    Task<OperationOutcome> ExecuteAsync(OperationEntity operation, Func<int, Task> reportProgress, CancellationToken ct);
}

public sealed record OperationOutcome(bool Succeeded, object? Results, IReadOnlyList<string>? Resources = null);

/// <summary>In-process queue of operation ids.</summary>
public sealed class OperationQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>();

    public void Enqueue(Guid id) => _channel.Writer.TryWrite(id);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

public sealed class OperationService(MuniDicomDbContext db, OperationQueue queue, DatabaseWriteGate gate)
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<OperationEntity> CreateAsync(string type, object input, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var operation = new OperationEntity
        {
            Id = Guid.NewGuid(),
            Type = type,
            Status = OperationStatuses.NotStarted,
            CreatedTime = now,
            LastUpdatedTime = now,
            InputJson = JsonSerializer.Serialize(input, JsonOptions),
        };
        using (await gate.AcquireAsync(ct))
        {
            db.Operations.Add(operation);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }

        queue.Enqueue(operation.Id);
        return operation;
    }

    public Task<OperationEntity?> GetAsync(Guid id, CancellationToken ct) =>
        db.Operations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, ct);
}

/// <summary>Background worker that drains the operation queue (and resumes unfinished operations at startup).</summary>
public sealed class OperationWorker(IServiceScopeFactory scopes, OperationQueue queue, ILogger<OperationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MuniDicomDbContext>();
                var pending = await db.Operations.AsNoTracking()
                    .Where(o => o.Status == OperationStatuses.NotStarted || o.Status == OperationStatuses.Running)
                    .OrderBy(o => o.CreatedTime).Select(o => o.Id).ToListAsync(stoppingToken);
                pending.ForEach(queue.Enqueue);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not resume pending operations");
        }

        await foreach (var id in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await RunAsync(id, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Operation {OperationId} crashed", id);
            }
        }
    }

    private async Task RunAsync(Guid id, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<MuniDicomDbContext>();
        var gate = services.GetRequiredService<DatabaseWriteGate>();
        var operation = await db.Operations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, ct);
        if (operation is null || !OperationStatuses.IsInProgress(operation.Status))
        {
            return;
        }

        var handler = services.GetServices<IOperationHandler>().FirstOrDefault(h => h.Type == operation.Type);

        async Task Update(Action<OperationEntity> change)
        {
            using (await gate.AcquireAsync(ct))
            {
                var tracked = await db.Operations.FirstAsync(o => o.Id == id, ct);
                change(tracked);
                tracked.LastUpdatedTime = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
            }
        }

        if (handler is null)
        {
            await Update(o => o.Status = OperationStatuses.Failed);
            return;
        }

        await Update(o => o.Status = OperationStatuses.Running);
        OperationOutcome outcome;
        try
        {
            outcome = await handler.ExecuteAsync(operation, p => Update(o => o.PercentComplete = Math.Clamp(p, 0, 99)), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Operation {OperationId} ({Type}) failed", id, operation.Type);
            outcome = new OperationOutcome(false, new { errors = new[] { "The operation failed unexpectedly." } });
        }

        await Update(o =>
        {
            o.Status = outcome.Succeeded ? OperationStatuses.Succeeded : OperationStatuses.Failed;
            o.PercentComplete = 100;
            o.ResultsJson = outcome.Results is null ? null : JsonSerializer.Serialize(outcome.Results, OperationService.JsonOptions);
            o.ResourcesJson = outcome.Resources is null ? null : JsonSerializer.Serialize(outcome.Resources, OperationService.JsonOptions);
        });
        logger.LogInformation("Operation {OperationId} ({Type}) finished: {Status}", id, operation.Type, outcome.Succeeded ? "succeeded" : "failed");
    }
}
