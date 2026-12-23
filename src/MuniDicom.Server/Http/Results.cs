using System.Net;
using System.Text;
using FellowOakDicom;
using MuniDicom.Core.Dicom;

namespace MuniDicom.Server.Http;

/// <summary>Writes a dicom+json document (single dataset, dataset array, or pre-serialized documents).</summary>
public sealed class DicomJsonResult : IResult
{
    private readonly object _payload;
    private readonly int _status;

    private DicomJsonResult(object payload, HttpStatusCode status)
    {
        _payload = payload;
        _status = (int)status;
    }

    public static DicomJsonResult Dataset(DicomDataset dataset, HttpStatusCode status = HttpStatusCode.OK) => new(dataset, status);

    public static DicomJsonResult Array(IReadOnlyList<DicomDataset> datasets) => new(datasets, HttpStatusCode.OK);

    public static DicomJsonResult Raw(IReadOnlyList<string> documents) => new(documents, HttpStatusCode.OK);

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        httpContext.Response.StatusCode = _status;
        httpContext.Response.ContentType = DicomJson.MediaType;
        var body = httpContext.Response.Body;
        switch (_payload)
        {
            case DicomDataset dataset:
                await body.WriteAsync(Encoding.UTF8.GetBytes(DicomJson.Serialize(dataset)), httpContext.RequestAborted);
                break;
            case IReadOnlyList<DicomDataset> datasets:
                await body.WriteAsync(Encoding.UTF8.GetBytes(DicomJson.SerializeArray(datasets)), httpContext.RequestAborted);
                break;
            case IReadOnlyList<string> documents:
                await DicomJson.WriteRawArrayAsync(body, documents, httpContext.RequestAborted);
                break;
        }
    }
}

/// <summary>One part of a multipart/related response; the content stream is disposed after it is written.</summary>
public sealed record MultipartPart(string ContentType, Stream Content);

/// <summary>Streams a multipart/related response. The first part is produced before headers are sent so errors map to status codes.</summary>
public sealed class MultipartRelatedResult(string type, IAsyncEnumerable<MultipartPart> parts) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        var ct = httpContext.RequestAborted;
        var boundary = Guid.NewGuid().ToString("N");
        await using var enumerator = parts.GetAsyncEnumerator(ct);
        var hasPart = await enumerator.MoveNextAsync();

        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        httpContext.Response.ContentType = $"multipart/related; type=\"{type}\"; boundary={boundary}";
        var body = httpContext.Response.Body;
        while (hasPart)
        {
            var part = enumerator.Current;
            await using (part.Content)
            {
                await body.WriteAsync(Encoding.ASCII.GetBytes($"--{boundary}\r\nContent-Type: {part.ContentType}\r\n\r\n"), ct);
                await part.Content.CopyToAsync(body, ct);
                await body.WriteAsync("\r\n"u8.ToArray(), ct);
            }

            hasPart = await enumerator.MoveNextAsync();
        }

        await body.WriteAsync(Encoding.ASCII.GetBytes($"--{boundary}--\r\n"), ct);
    }
}

/// <summary>Writes a single stream with the given content type.</summary>
public sealed class StreamPartResult(MultipartPart part) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        await using (part.Content)
        {
            httpContext.Response.StatusCode = StatusCodes.Status200OK;
            httpContext.Response.ContentType = part.ContentType;
            if (part.Content.CanSeek)
            {
                httpContext.Response.ContentLength = part.Content.Length - part.Content.Position;
            }

            await part.Content.CopyToAsync(httpContext.Response.Body, httpContext.RequestAborted);
        }
    }
}
