using System.Text.RegularExpressions;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Errors;

namespace MuniDicom.Server.Http;

/// <summary>
/// Strips the optional API version (<c>/v1</c>, <c>/v1.0-prerelease</c>, <c>/v2</c>) and partition (<c>/partitions/{name}</c>)
/// prefixes into <see cref="HttpRequest.PathBase"/> so every resource route is mapped once at the root.
/// </summary>
public sealed partial class ApiPathMiddleware(RequestDelegate next)
{
    public const string ApiVersionKey = "munidicom.apiVersion";
    public const string PartitionKey = "munidicom.partition";
    public const string RootPathBaseKey = "munidicom.rootPathBase";

    [GeneratedRegex(@"^/(v1\.0-prerelease|v1|v2)(?=/|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionPrefix();

    [GeneratedRegex(@"^/partitions/([^/]+)(?=/.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PartitionPrefix();

    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        context.Items[RootPathBaseKey] = request.PathBase.Value ?? string.Empty;
        var path = request.Path.Value ?? string.Empty;
        var consumed = string.Empty;

        var version = VersionPrefix().Match(path);
        if (version.Success)
        {
            context.Items[ApiVersionKey] = version.Groups[1].Value.ToLowerInvariant();
            consumed += version.Value;
            path = path[version.Length..];
        }

        var partition = PartitionPrefix().Match(path);
        if (partition.Success)
        {
            var name = Uri.UnescapeDataString(partition.Groups[1].Value);
            if (!DicomIdentifierValidator.IsValidPartitionName(name))
            {
                throw DicomServiceException.BadRequest(
                    $"Partition name '{(name.Length > 80 ? name[..80] : name)}' is invalid. Partition names can contain only alphanumeric characters, '.', '-' and '_' and be at most 64 characters.");
            }

            context.Items[PartitionKey] = name;
            consumed += partition.Value;
            path = path[partition.Length..];
        }

        if (consumed.Length > 0)
        {
            request.PathBase = request.PathBase.Add(new PathString(consumed));
            request.Path = new PathString(path.Length == 0 ? "/" : path);
        }

        return next(context);
    }
}
