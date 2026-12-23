using System.Globalization;
using System.Text;
using System.Text.Json;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Services;
using MuniDicom.Server.Http;

namespace MuniDicom.Server.Endpoints;

/// <summary>Change feed (Azure non-standard API).</summary>
public static class ChangeFeedEndpoints
{
    private const int MaxLimit = 200;

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/changefeed", ListAsync);
        app.MapGet("/changefeed/latest", LatestAsync);
    }

    private static async Task ListAsync(HttpContext ctx, ChangeFeedService svc)
    {
        var request = ctx.Request;
        var windowed = ctx.GetApiVersion() is null or "v2";
        var offset = ParseLong(request, "offset", 0);
        var limit = (int)ParseLong(request, "limit", windowed ? 100 : 10);
        if (limit < 1 || limit > MaxLimit)
        {
            throw DicomServiceException.BadRequest($"The limit must be between 1 and {MaxLimit}.");
        }

        if (offset < 0)
        {
            throw DicomServiceException.BadRequest("The offset must be a non-negative integer.");
        }

        var start = ParseTime(request, "startTime");
        var end = ParseTime(request, "endTime");
        if (!windowed && (start is not null || end is not null))
        {
            throw DicomServiceException.BadRequest("startTime and endTime are only supported in API v2.");
        }

        if (start is not null && end is not null && start >= end)
        {
            throw DicomServiceException.BadRequest("startTime must be before endTime.");
        }

        var partition = ctx.HasExplicitPartition() ? ctx.GetPartitionName() : null;
        var items = await svc.GetAsync(offset, limit, IncludeMetadata(request), start, end, windowed, partition, ctx.RequestAborted);
        await WriteAsync(ctx, w =>
        {
            w.WriteStartArray();
            foreach (var item in items)
            {
                WriteEntry(w, item);
            }

            w.WriteEndArray();
        });
    }

    private static async Task LatestAsync(HttpContext ctx, ChangeFeedService svc)
    {
        var partition = ctx.HasExplicitPartition() ? ctx.GetPartitionName() : null;
        var item = await svc.GetLatestAsync(IncludeMetadata(ctx.Request), partition, ctx.RequestAborted);
        if (item is null)
        {
            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        await WriteAsync(ctx, w => WriteEntry(w, item));
    }

    private static async Task WriteAsync(HttpContext ctx, Action<Utf8JsonWriter> write)
    {
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
    }

    private static void WriteEntry(Utf8JsonWriter w, ChangeFeedItem item)
    {
        w.WriteStartObject();
        w.WriteNumber("Sequence", item.Sequence);
        w.WriteString("PartitionName", item.PartitionName);
        w.WriteString("StudyInstanceUid", item.StudyInstanceUid);
        w.WriteString("SeriesInstanceUid", item.SeriesInstanceUid);
        w.WriteString("SopInstanceUid", item.SopInstanceUid);
        w.WriteString("Action", item.Action);
        w.WriteString("Timestamp", item.Timestamp);
        w.WriteString("State", item.State);
        if (item.MetadataJson is not null)
        {
            w.WritePropertyName("Metadata");
            w.WriteRawValue(Encoding.UTF8.GetBytes(item.MetadataJson), skipInputValidation: true);
        }

        w.WriteEndObject();
    }

    private static bool IncludeMetadata(HttpRequest request) =>
        !request.Query.TryGetValue("includeMetadata", out var value) || !bool.TryParse(value, out var include) || include;

    private static long ParseLong(HttpRequest request, string name, long fallback)
    {
        if (!request.Query.TryGetValue(name, out var value))
        {
            return fallback;
        }

        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
            ? result
            : throw DicomServiceException.BadRequest($"The parameter '{name}' must be an integer.");
    }

    private static DateTime? ParseTime(HttpRequest request, string name)
    {
        if (!request.Query.TryGetValue(name, out var value))
        {
            return null;
        }

        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.UtcDateTime
            : throw DicomServiceException.BadRequest($"The parameter '{name}' must be an ISO 8601 date/time.");
    }
}
