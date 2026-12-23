using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;
using MuniDicom.Core.Dicom;

namespace MuniDicom.Server.Http;

public static class HttpContextExtensions
{
    public static string GetPartitionName(this HttpContext context) =>
        context.Items.TryGetValue(ApiPathMiddleware.PartitionKey, out var value) && value is string name
            ? name
            : DicomIdentifierValidator.DefaultPartitionName;

    public static bool HasExplicitPartition(this HttpContext context) => context.Items.ContainsKey(ApiPathMiddleware.PartitionKey);

    public static string? GetApiVersion(this HttpContext context) =>
        context.Items.TryGetValue(ApiPathMiddleware.ApiVersionKey, out var value) ? value as string : null;

    /// <summary>scheme://host[:port] (or the configured public base URL).</summary>
    public static string GetOrigin(this HttpContext context)
    {
        var configured = context.RequestServices.GetRequiredService<IOptions<MuniDicomOptions>>().Value.Server.PublicBaseUrl;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.TrimEnd('/');
        }

        return $"{context.Request.Scheme}://{context.Request.Host}";
    }

    /// <summary>Base URL of DICOMweb resources for the current request, including version and partition.</summary>
    public static string GetResourceBaseUrl(this HttpContext context) => context.GetOrigin() + context.Request.PathBase.Value;

    /// <summary>Base URL including only the API version (used for non-partitioned resources such as operations).</summary>
    public static string GetVersionBaseUrl(this HttpContext context)
    {
        var root = context.Items.TryGetValue(ApiPathMiddleware.RootPathBaseKey, out var value) ? value as string : string.Empty;
        var version = context.GetApiVersion();
        return context.GetOrigin() + root + (version is null ? string.Empty : "/" + version);
    }

    public static bool RequestsOriginalVersion(this HttpContext context) =>
        context.Request.Headers.TryGetValue("msdicom-request-original", out var value) && bool.TryParse(value.ToString(), out var flag) && flag;

    public static IEnumerable<KeyValuePair<string, string?>> QueryPairs(this HttpRequest request) =>
        request.Query.SelectMany(q => q.Value.Select(v => new KeyValuePair<string, string?>(q.Key, v)));
}
