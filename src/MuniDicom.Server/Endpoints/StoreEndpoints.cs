using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Services;
using MuniDicom.Core.Storage;
using MuniDicom.Server.Http;
using System.Net;
using MuniDicom.Core.Configuration;
using Microsoft.Extensions.Options;

namespace MuniDicom.Server.Endpoints;

/// <summary>STOW-RS (POST) and Azure v2 upsert (PUT).</summary>
public static class StoreEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapPost("/studies", (HttpContext ctx, StoreService store, TempFiles temp, IOptions<MuniDicomOptions> options) => StoreAsync(ctx, null, false, store, temp, options));
        app.MapPost("/studies/{study}", (HttpContext ctx, string study, StoreService store, TempFiles temp, IOptions<MuniDicomOptions> options) => StoreAsync(ctx, study, false, store, temp, options));
        app.MapPut("/studies", (HttpContext ctx, StoreService store, TempFiles temp, IOptions<MuniDicomOptions> options) => StoreAsync(ctx, null, true, store, temp, options));
        app.MapPut("/studies/{study}", (HttpContext ctx, string study, StoreService store, TempFiles temp, IOptions<MuniDicomOptions> options) => StoreAsync(ctx, study, true, store, temp, options));
    }

    private static async Task<IResult> StoreAsync(HttpContext ctx, string? study, bool upsert, StoreService store, TempFiles temp, IOptions<MuniDicomOptions> options)
    {
        if (study is not null)
        {
            DicomIdentifierValidator.ValidateUid(study, "StudyInstanceUID");
        }

        AcceptNegotiator.EnsureJson(ctx.Request);
        var ct = ctx.RequestAborted;
        var partition = ctx.GetPartitionName();
        if (!MediaTypeHeaderValue.TryParse(ctx.Request.ContentType, out var contentType))
        {
            throw DicomServiceException.UnsupportedMediaType("The Content-Type must be multipart/related; type=\"application/dicom\" or application/dicom.");
        }

        var mediaType = contentType.MediaType.Value?.ToLowerInvariant();
        var results = new List<StoreInstanceResult>();
        if (mediaType == AcceptNegotiator.ApplicationDicom)
        {
            if (await StorePartAsync(ctx.Request.Body, partition, study, upsert, store, temp, ct) is { } result)
            {
                results.Add(result);
            }
        }
        else if (mediaType == AcceptNegotiator.MultipartRelated)
        {
            var type = contentType.Parameters.FirstOrDefault(p => p.Name.Equals("type", StringComparison.OrdinalIgnoreCase));
            var typeValue = type is null ? null : HeaderUtilities.RemoveQuotes(type.Value).Value;
            if (typeValue is not null && !typeValue.Equals(AcceptNegotiator.ApplicationDicom, StringComparison.OrdinalIgnoreCase))
            {
                throw DicomServiceException.UnsupportedMediaType($"The multipart type '{typeValue}' is not supported; only application/dicom is supported.");
            }

            var boundary = HeaderUtilities.RemoveQuotes(contentType.Boundary).Value;
            if (string.IsNullOrEmpty(boundary))
            {
                throw DicomServiceException.BadRequest("The multipart boundary is missing.");
            }

            var reader = new MultipartReader(boundary, ctx.Request.Body)
            {
                BodyLengthLimit = options.Value.Limits.MaxRequestBodySize,
                HeadersLengthLimit = 64 * 1024,
            };

            MultipartSection? section;
            var emptyBody = false;
            while (!emptyBody && (section = await ReadSectionAsync(reader, ct)) is not null)
            {
                var partType = section.ContentType is { } pt && MediaTypeHeaderValue.TryParse(pt, out var parsed) ? parsed.MediaType.Value : null;
                if (partType is not null && !partType.Equals(AcceptNegotiator.ApplicationDicom, StringComparison.OrdinalIgnoreCase))
                {
                    await section.Body.CopyToAsync(Stream.Null, ct);
                    results.Add(new StoreInstanceResult(null, null, null, null, StoreFailureCodes.ValidationFailure, [],
                        [$"DICOM100: The part media type '{partType}' is not supported."]));
                    continue;
                }

                if (await StorePartAsync(section.Body, partition, study, upsert, store, temp, ct, boundary) is { } result)
                {
                    results.Add(result);
                }
                else
                {
                    emptyBody = true;
                }
            }
        }
        else
        {
            throw DicomServiceException.UnsupportedMediaType("The Content-Type must be multipart/related; type=\"application/dicom\" or application/dicom.");
        }

        var (status, dataset) = StoreResponseBuilder.Build(results, ctx.GetResourceBaseUrl(), study);
        return dataset is null ? Results.NoContent() : DicomJsonResult.Dataset(dataset, status);
    }

    private static async Task<MultipartSection?> ReadSectionAsync(MultipartReader reader, CancellationToken ct)
    {
        try
        {
            return await reader.ReadNextSectionAsync(ct);
        }
        catch (IOException ex)
        {
            throw DicomServiceException.BadRequest("The multipart request body is malformed: " + ex.Message);
        }
        catch (InvalidDataException ex)
        {
            throw new DicomServiceException(HttpStatusCode.BadRequest, "The multipart request body is malformed: " + ex.Message);
        }
    }

    /// <summary>Spools and stores one part; returns null for an empty trailing part.</summary>
    private static async Task<StoreInstanceResult?> StorePartAsync(
        Stream body, string partition, string? study, bool upsert, StoreService store, TempFiles temp, CancellationToken ct, string? boundary = null)
    {
        await using var spool = temp.Create();
        try
        {
            await body.CopyToAsync(spool, ct);
        }
        catch (InvalidDataException ex)
        {
            throw DicomServiceException.BadRequest("The request body is too large or malformed: " + ex.Message);
        }
        catch (IOException) when (spool.Length == 0 || IsOnlyClosingDelimiter(spool, boundary))
        {
            // A multipart body without parts (only delimiters) means "no content" (204), like Azure.
            return null;
        }
        catch (IOException ex)
        {
            throw DicomServiceException.BadRequest("The multipart request body is malformed: " + ex.Message);
        }

        if (spool.Length == 0)
        {
            return null;
        }

        spool.Position = 0;
        return await store.StoreAsync(partition, study, spool, upsert, ct);
    }

    private static bool IsOnlyClosingDelimiter(Stream spool, string? boundary)
    {
        if (boundary is null || spool.Length > boundary.Length + 8)
        {
            return false;
        }

        spool.Position = 0;
        using var reader = new StreamReader(spool, leaveOpen: true);
        return reader.ReadToEnd().Trim() == $"--{boundary}--";
    }
}
