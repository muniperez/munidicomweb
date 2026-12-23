using System.Reflection;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;
using MuniDicom.Core.Data;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Services;
using MuniDicom.Core.Storage;

namespace MuniDicom.Server.Endpoints;

/// <summary>Health checks, partitions and a small capability document.</summary>
public static class SystemEndpoints
{
    public static readonly string Version =
        typeof(SystemEndpoints).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/health", HealthAsync).AllowAnonymous();
        app.MapGet("/health/check", HealthAsync).AllowAnonymous();
        app.MapGet("/", Capabilities).AllowAnonymous();
        app.MapGet("/partitions", PartitionsAsync);
    }

    private static async Task<IResult> HealthAsync(HttpContext ctx, MuniDicomDbContext db)
    {
        var healthy = await db.Database.CanConnectAsync(ctx.RequestAborted);
        return Results.Json(new { status = healthy ? "Healthy" : "Unhealthy" }, statusCode: healthy ? 200 : 503);
    }

    private static IResult Capabilities(IOptions<MuniDicomOptions> options, IBlobStore blobs) => Results.Json(new
    {
        name = "munidicom",
        version = Version,
        apiVersions = new[] { "v1", "v1.0-prerelease", "v2" },
        storage = blobs.Name,
        database = options.Value.Database.Provider,
        authentication = options.Value.Auth.Mode,
        nativeCodecs = DicomRuntime.NativeCodecsEnabled,
        services = new[] { "STOW-RS", "WADO-RS", "QIDO-RS", "DELETE", "UPS-RS", "ChangeFeed", "ExtendedQueryTags", "BulkUpdate", "Partitions" },
    });

    private static async Task<IResult> PartitionsAsync(HttpContext ctx, PartitionService svc)
    {
        var partitions = await svc.ListAsync(ctx.RequestAborted);
        return Results.Json(partitions.Select(p => new { partitionKey = p.Key, partitionName = p.Name, createdDate = p.CreatedDate }));
    }
}
