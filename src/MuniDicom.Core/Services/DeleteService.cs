using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Storage;

namespace MuniDicom.Core.Services;

/// <summary>Deletes studies, series and instances (index rows and blobs).</summary>
public sealed class DeleteService(
    MuniDicomDbContext db,
    IBlobStore blobs,
    RetrieveService retrieve,
    DatabaseWriteGate gate,
    ILogger<DeleteService> logger)
{
    public async Task DeleteAsync(string partitionName, string studyUid, string? seriesUid, string? sopUid, CancellationToken ct)
    {
        // Resolves (and 404s) using the same rules as retrieve.
        var locations = await retrieve.GetInstancesAsync(partitionName, studyUid, seriesUid, sopUid, ct);
        var keys = locations.Select(l => l.Key).ToList();

        using (await gate.AcquireAsync(ct))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var instances = await db.Instances.Where(i => keys.Contains(i.Key)).ToListAsync(ct);
            var seriesKeys = instances.Select(i => i.SeriesKey).Distinct().ToList();
            var studyKeys = instances.Select(i => i.StudyKey).Distinct().ToList();
            var now = DateTime.UtcNow;

            await db.ExtendedQueryTagValues.Where(v => v.InstanceKey != null && keys.Contains(v.InstanceKey.Value)).ExecuteDeleteAsync(ct);
            foreach (var instance in instances)
            {
                db.ChangeFeed.Add(new ChangeFeedEntity
                {
                    Timestamp = now,
                    Action = ChangeFeedAction.Delete,
                    PartitionKey = instance.PartitionKey,
                    PartitionName = partitionName,
                    StudyInstanceUid = instance.StudyInstanceUid,
                    SeriesInstanceUid = instance.SeriesInstanceUid,
                    SopInstanceUid = instance.SopInstanceUid,
                    Version = instance.Version,
                });
            }

            db.Instances.RemoveRange(instances);
            await db.SaveChangesAsync(ct);

            var emptySeries = await db.Series.Where(s => seriesKeys.Contains(s.Key) && !db.Instances.Any(i => i.SeriesKey == s.Key)).Select(s => s.Key).ToListAsync(ct);
            await db.ExtendedQueryTagValues.Where(v => v.SeriesKey != null && emptySeries.Contains(v.SeriesKey.Value)).ExecuteDeleteAsync(ct);
            await db.Series.Where(s => emptySeries.Contains(s.Key)).ExecuteDeleteAsync(ct);

            var emptyStudies = await db.Studies.Where(s => studyKeys.Contains(s.Key) && !db.Instances.Any(i => i.StudyKey == s.Key)).Select(s => s.Key).ToListAsync(ct);
            await db.ExtendedQueryTagValues.Where(v => emptyStudies.Contains(v.StudyKey)).ExecuteDeleteAsync(ct);
            await db.Studies.Where(s => emptyStudies.Contains(s.Key)).ExecuteDeleteAsync(ct);

            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }

        foreach (var location in locations)
        {
            await DeleteBlobQuietlyAsync(location.BlobKey(), ct);
            if (location.OriginalVersion is not null && location.OriginalVersion != location.Version)
            {
                await DeleteBlobQuietlyAsync(location.BlobKey(original: true), ct);
            }
        }
    }

    private async Task DeleteBlobQuietlyAsync(string key, CancellationToken ct)
    {
        try
        {
            await blobs.DeleteAsync(key, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to delete blob {Key}; it is now orphaned", key);
        }
    }
}
