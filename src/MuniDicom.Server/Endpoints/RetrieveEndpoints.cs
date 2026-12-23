using System.Globalization;
using System.Runtime.CompilerServices;
using FellowOakDicom;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Services;
using MuniDicom.Core.Storage;
using MuniDicom.Server.Http;

namespace MuniDicom.Server.Endpoints;

/// <summary>WADO-RS: instances, metadata, frames, rendered/thumbnail and bulk data.</summary>
public static class RetrieveEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/studies/{study}", (HttpContext ctx, string study, RetrieveService svc, TempFiles temp) => InstancesAsync(ctx, study, null, null, svc, temp));
        app.MapGet("/studies/{study}/series/{series}", (HttpContext ctx, string study, string series, RetrieveService svc, TempFiles temp) => InstancesAsync(ctx, study, series, null, svc, temp));
        app.MapGet("/studies/{study}/series/{series}/instances/{instance}", (HttpContext ctx, string study, string series, string instance, RetrieveService svc, TempFiles temp) => InstancesAsync(ctx, study, series, instance, svc, temp));

        app.MapGet("/studies/{study}/metadata", (HttpContext ctx, string study, RetrieveService svc) => MetadataAsync(ctx, study, null, null, svc));
        app.MapGet("/studies/{study}/series/{series}/metadata", (HttpContext ctx, string study, string series, RetrieveService svc) => MetadataAsync(ctx, study, series, null, svc));
        app.MapGet("/studies/{study}/series/{series}/instances/{instance}/metadata", (HttpContext ctx, string study, string series, string instance, RetrieveService svc) => MetadataAsync(ctx, study, series, instance, svc));

        app.MapGet("/studies/{study}/series/{series}/instances/{instance}/frames/{frames}", (HttpContext ctx, string study, string series, string instance, string frames, RetrieveService svc) => FramesAsync(ctx, study, series, instance, frames, svc));

        app.MapGet("/studies/{study}/rendered", (HttpContext ctx, string study, RetrieveService svc) => RenderedAsync(ctx, study, null, null, null, false, svc));
        app.MapGet("/studies/{study}/thumbnail", (HttpContext ctx, string study, RetrieveService svc) => RenderedAsync(ctx, study, null, null, null, true, svc));
        app.MapGet("/studies/{study}/series/{series}/rendered", (HttpContext ctx, string study, string series, RetrieveService svc) => RenderedAsync(ctx, study, series, null, null, false, svc));
        app.MapGet("/studies/{study}/series/{series}/thumbnail", (HttpContext ctx, string study, string series, RetrieveService svc) => RenderedAsync(ctx, study, series, null, null, true, svc));
        app.MapGet("/studies/{study}/series/{series}/instances/{instance}/rendered", (HttpContext ctx, string study, string series, string instance, RetrieveService svc) => RenderedAsync(ctx, study, series, instance, null, false, svc));
        app.MapGet("/studies/{study}/series/{series}/instances/{instance}/thumbnail", (HttpContext ctx, string study, string series, string instance, RetrieveService svc) => RenderedAsync(ctx, study, series, instance, null, true, svc));
        app.MapGet("/studies/{study}/series/{series}/instances/{instance}/frames/{frame:int}/rendered", (HttpContext ctx, string study, string series, string instance, int frame, RetrieveService svc) => RenderedAsync(ctx, study, series, instance, frame, false, svc));
        app.MapGet("/studies/{study}/series/{series}/instances/{instance}/frames/{frame:int}/thumbnail", (HttpContext ctx, string study, string series, string instance, int frame, RetrieveService svc) => RenderedAsync(ctx, study, series, instance, frame, true, svc));

        app.MapGet("/studies/{study}/series/{series}/instances/{instance}/bulkdata/{tag}", (HttpContext ctx, string study, string series, string instance, string tag, RetrieveService svc) => BulkDataAsync(ctx, study, series, instance, tag, svc));
    }

    private static async Task<IResult> InstancesAsync(HttpContext ctx, string study, string? series, string? instance, RetrieveService svc, TempFiles temp)
    {
        var single = instance is not null;
        var (multipart, transferSyntax) = AcceptNegotiator.ForInstances(ctx.Request, single);
        if (transferSyntax != TranscodingService.Original)
        {
            TranscodingService.ResolveTarget(transferSyntax);
        }

        var original = ctx.RequestsOriginalVersion();
        var instances = await svc.GetInstancesAsync(ctx.GetPartitionName(), study, series, instance, ctx.RequestAborted);
        var parts = InstanceParts(instances, transferSyntax, original, svc, temp, ctx.RequestAborted);
        if (multipart)
        {
            return new MultipartRelatedResult(AcceptNegotiator.ApplicationDicom, parts);
        }

        await using var enumerator = parts.GetAsyncEnumerator(ctx.RequestAborted);
        await enumerator.MoveNextAsync();
        return new StreamPartResult(enumerator.Current);
    }

    private static async IAsyncEnumerable<MultipartPart> InstanceParts(
        List<InstanceLocation> instances, string transferSyntax, bool original, RetrieveService svc, TempFiles temp, [EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var instance in instances)
        {
            if (TranscodingService.IsOriginal(transferSyntax, instance.TransferSyntaxUid))
            {
                var stream = await svc.OpenAsync(instance, original, ct);
                yield return new MultipartPart($"application/dicom; transfer-syntax={instance.TransferSyntaxUid}", stream);
                continue;
            }

            var target = TranscodingService.ResolveTarget(transferSyntax);
            var (file, source) = await svc.OpenDicomAsync(instance, original, ct);
            var output = temp.Create();
            await using (source)
            {
                var transcoded = TranscodingService.Transcode(file, target);
                await transcoded.SaveAsync(output);
            }

            output.Position = 0;
            yield return new MultipartPart($"application/dicom; transfer-syntax={transferSyntax}", output);
        }
    }

    private static async Task<IResult> MetadataAsync(HttpContext ctx, string study, string? series, string? instance, RetrieveService svc)
    {
        AcceptNegotiator.EnsureJson(ctx.Request);
        var (etag, documents) = await svc.GetMetadataAsync(ctx.GetPartitionName(), study, series, instance, ctx.RequestsOriginalVersion(), ctx.RequestAborted);
        ctx.Response.Headers.ETag = etag;
        var ifNoneMatch = ctx.Request.Headers.IfNoneMatch.ToString();
        if (!string.IsNullOrEmpty(ifNoneMatch) && ifNoneMatch.Split(',').Any(v => v.Trim() == etag || v.Trim() == "*"))
        {
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }

        return DicomJsonResult.Raw(documents);
    }

    private static async Task<IResult> FramesAsync(HttpContext ctx, string study, string series, string instance, string frames, RetrieveService svc)
    {
        var frameNumbers = ParseFrames(frames);
        var (multipart, transferSyntax) = AcceptNegotiator.ForFrames(ctx.Request, frameNumbers.Count);
        if (transferSyntax != TranscodingService.Original)
        {
            TranscodingService.ResolveTarget(transferSyntax);
        }

        var location = (await svc.GetInstancesAsync(ctx.GetPartitionName(), study, series, instance, ctx.RequestAborted))[0];
        var (file, source) = await svc.OpenDicomAsync(location, ctx.RequestsOriginalVersion(), ctx.RequestAborted);
        List<MultipartPart> parts;
        await using (source)
        {
            var buffers = TranscodingService.GetFrames(file.Dataset, frameNumbers, transferSyntax);
            var ts = TranscodingService.ResponseTransferSyntax(transferSyntax, file.Dataset.InternalTransferSyntax.UID.UID);
            parts = buffers.Select(b => new MultipartPart($"application/octet-stream; transfer-syntax={ts}", new MemoryStream(b.Data, writable: false))).ToList();
        }

        return multipart ? new MultipartRelatedResult(AcceptNegotiator.ApplicationOctetStream, parts.ToAsyncEnumerable()) : new StreamPartResult(parts[0]);
    }

    private static async Task<IResult> RenderedAsync(HttpContext ctx, string study, string? series, string? instance, int? frame, bool thumbnail, RetrieveService svc)
    {
        var format = AcceptNegotiator.ForRendered(ctx.Request);
        var quality = 100;
        if (ctx.Request.Query.TryGetValue("quality", out var q) && (!int.TryParse(q, NumberStyles.Integer, CultureInfo.InvariantCulture, out quality) || quality < 1 || quality > 100))
        {
            throw DicomServiceException.BadRequest("The quality must be an integer between 1 and 100.");
        }

        var viewport = ParseViewport(ctx.Request) ?? (thumbnail ? (RenderService.DefaultThumbnailSize, RenderService.DefaultThumbnailSize) : null);
        var instances = await svc.GetInstancesAsync(ctx.GetPartitionName(), study, series, instance, ctx.RequestAborted);
        var location = instances.FirstOrDefault(i => i.HasPixelData) ?? instances[0];
        var (file, source) = await svc.OpenDicomAsync(location, ctx.RequestsOriginalVersion(), ctx.RequestAborted);
        var output = new MemoryStream();
        await using (source)
        {
            await RenderService.RenderAsync(file.Dataset, (frame ?? 1) - 1, format, quality, viewport, output, ctx.RequestAborted);
        }

        output.Position = 0;
        return new StreamPartResult(new MultipartPart(RenderService.MediaType(format), output));
    }

    private static async Task<IResult> BulkDataAsync(HttpContext ctx, string study, string series, string instance, string tag, RetrieveService svc)
    {
        AcceptNegotiator.EnsureBulkData(ctx.Request);
        var dicomTag = Core.Query.QidoQuery.ParseAttributeId(tag) ?? throw DicomServiceException.BadRequest($"The tag '{tag}' is invalid.");
        var location = (await svc.GetInstancesAsync(ctx.GetPartitionName(), study, series, instance, ctx.RequestAborted))[0];
        var (file, source) = await svc.OpenDicomAsync(location, ctx.RequestsOriginalVersion(), ctx.RequestAborted);
        byte[] data;
        await using (source)
        {
            var item = file.Dataset.FirstOrDefault(i => i.Tag.Group == dicomTag.Group && i.Tag.Element == dicomTag.Element)
                ?? throw DicomServiceException.NotFound("The specified bulk data attribute cannot be found.");
            data = item switch
            {
                DicomFragmentSequence fragments => fragments.Fragments.SelectMany(f => f.Data).ToArray(),
                DicomElement element => element.Buffer.Data,
                _ => throw DicomServiceException.NotFound("The specified attribute is not bulk data."),
            };
        }

        var part = new MultipartPart(AcceptNegotiator.ApplicationOctetStream, new MemoryStream(data, writable: false));
        return new MultipartRelatedResult(AcceptNegotiator.ApplicationOctetStream, new[] { part }.ToAsyncEnumerable());
    }

    private static List<int> ParseFrames(string frames)
    {
        var result = new List<int>();
        foreach (var token in Uri.UnescapeDataString(frames).Split(',', StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var frame) || frame < 1)
            {
                throw DicomServiceException.BadRequest($"The frame list '{frames}' is invalid; frames are 1-based integers separated by commas.");
            }

            result.Add(frame);
        }

        return result;
    }

    private static (int, int)? ParseViewport(HttpRequest request)
    {
        if (!request.Query.TryGetValue("viewport", out var value))
        {
            return null;
        }

        var parts = value.ToString().Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length >= 2
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h)
            && w is > 0 and <= 8192 && h is > 0 and <= 8192)
        {
            return (w, h);
        }

        throw DicomServiceException.BadRequest("The viewport must be 'width,height' with positive integers.");
    }
}
