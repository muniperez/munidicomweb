using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Services;

namespace MuniDicom.Server.Http;

/// <summary>One entry of the Accept header.</summary>
public sealed record AcceptEntry(string MediaType, string? Type, string? TransferSyntax, double Quality);

/// <summary>Content negotiation following PS3.18 and the Azure DICOM service conventions.</summary>
public static class AcceptNegotiator
{
    public const string ApplicationDicom = "application/dicom";
    public const string ApplicationOctetStream = "application/octet-stream";
    public const string MultipartRelated = "multipart/related";

    public static List<AcceptEntry> Parse(HttpRequest request)
    {
        var header = request.Headers.Accept;
        if (StringValues.IsNullOrEmpty(header) || !MediaTypeHeaderValue.TryParseList(header, out var values) || values.Count == 0)
        {
            return [new AcceptEntry("*/*", null, null, 1)];
        }

        return values
            .Select((v, index) => (Entry: new AcceptEntry(
                v.MediaType.Value?.ToLowerInvariant() ?? "*/*",
                Param(v, "type")?.ToLowerInvariant(),
                Param(v, "transfer-syntax"),
                v.Quality ?? 1), index))
            .OrderByDescending(x => x.Entry.Quality)
            .ThenBy(x => x.index)
            .Select(x => x.Entry)
            .Where(e => e.Quality > 0)
            .ToList();
    }

    /// <summary>Negotiates retrieval of DICOM instances. <paramref name="singleInstance"/> allows a single-part application/dicom response.</summary>
    public static (bool Multipart, string TransferSyntax) ForInstances(HttpRequest request, bool singleInstance)
    {
        foreach (var entry in Parse(request))
        {
            switch (entry.MediaType)
            {
                case "*/*":
                    return (!singleInstance, entry.TransferSyntax ?? TranscodingService.Original);
                case ApplicationDicom when singleInstance:
                    return (false, entry.TransferSyntax ?? TranscodingService.ExplicitVrLittleEndian);
                case MultipartRelated when entry.Type is null or ApplicationDicom:
                    return (true, entry.TransferSyntax ?? TranscodingService.ExplicitVrLittleEndian);
            }
        }

        throw DicomServiceException.NotAcceptable("The requested media type is not supported.");
    }

    public static (bool Multipart, string TransferSyntax) ForFrames(HttpRequest request, int frameCount)
    {
        foreach (var entry in Parse(request))
        {
            switch (entry.MediaType)
            {
                case "*/*":
                    return (true, entry.TransferSyntax ?? TranscodingService.Original);
                case ApplicationOctetStream when frameCount == 1:
                    return (false, entry.TransferSyntax ?? TranscodingService.ExplicitVrLittleEndian);
                case MultipartRelated when entry.Type is null or ApplicationOctetStream:
                    return (true, entry.TransferSyntax ?? TranscodingService.ExplicitVrLittleEndian);
            }
        }

        throw DicomServiceException.NotAcceptable("The requested media type is not supported for frames.");
    }

    public static RenderFormat ForRendered(HttpRequest request)
    {
        foreach (var entry in Parse(request))
        {
            switch (entry.MediaType)
            {
                case "*/*" or "image/*" or "image/jpeg":
                    return RenderFormat.Jpeg;
                case "image/png":
                    return RenderFormat.Png;
                case "image/gif":
                    return RenderFormat.Gif;
            }
        }

        throw DicomServiceException.NotAcceptable("The requested media type is not supported for rendering; use image/jpeg, image/png or image/gif.");
    }

    public static void EnsureJson(HttpRequest request)
    {
        if (Parse(request).Any(e => e.MediaType is "*/*" or "application/*" or "application/dicom+json" or "application/json"))
        {
            return;
        }

        throw DicomServiceException.NotAcceptable("The requested media type is not supported; use application/dicom+json.");
    }

    public static void EnsureBulkData(HttpRequest request)
    {
        if (Parse(request).Any(e => e.MediaType is "*/*" or ApplicationOctetStream || (e.MediaType == MultipartRelated && e.Type is null or ApplicationOctetStream)))
        {
            return;
        }

        throw DicomServiceException.NotAcceptable("The requested media type is not supported for bulk data.");
    }

    private static string? Param(MediaTypeHeaderValue value, string name)
    {
        var parameter = value.Parameters.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (parameter is null)
        {
            return null;
        }

        var raw = HeaderUtilities.RemoveQuotes(parameter.Value).Value?.Trim();
        return string.IsNullOrEmpty(raw) ? null : raw;
    }
}
