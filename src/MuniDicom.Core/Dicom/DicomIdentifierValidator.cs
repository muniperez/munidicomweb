using System.Text.RegularExpressions;
using MuniDicom.Core.Errors;

namespace MuniDicom.Core.Dicom;

/// <summary>
/// Validates identifiers before they are used in database queries or blob keys.
/// Every value accepted here is guaranteed to be safe as a single path segment.
/// </summary>
public static partial class DicomIdentifierValidator
{
    public const int MaxUidLength = 64;
    public const int MaxPartitionNameLength = 64;
    public const string DefaultPartitionName = "Microsoft.Default";

    /// <summary>Allow Azure-style lenient UIDs (letters and '-'). Set once at startup from configuration.</summary>
    public static bool AllowLenientUids { get; set; }

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex StrictUid();

    [GeneratedRegex(@"^[A-Za-z0-9]+([.\-][A-Za-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex LenientUid();

    [GeneratedRegex(@"^[A-Za-z0-9._\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PartitionName();

    public static bool IsValidUid(string? uid)
    {
        if (string.IsNullOrEmpty(uid) || uid.Length > MaxUidLength)
        {
            return false;
        }

        return StrictUid().IsMatch(uid) || (AllowLenientUids && LenientUid().IsMatch(uid));
    }

    public static string ValidateUid(string? uid, string name)
    {
        if (!IsValidUid(uid))
        {
            throw DicomServiceException.BadRequest($"DICOM100: {name} value '{Truncate(uid)}' is not a valid UID.");
        }

        return uid!;
    }

    public static bool IsValidPartitionName(string? name) =>
        !string.IsNullOrEmpty(name)
        && name.Length <= MaxPartitionNameLength
        && PartitionName().IsMatch(name)
        && name.Trim('.').Length > 0;

    public static string ValidatePartitionName(string? name)
    {
        if (!IsValidPartitionName(name))
        {
            throw DicomServiceException.BadRequest(
                $"Partition name '{Truncate(name)}' is invalid. Partition names can contain only alphanumeric characters, '.', '-' and '_' and be at most {MaxPartitionNameLength} characters.");
        }

        return name!;
    }

    private static string Truncate(string? value) => value is null ? string.Empty : value.Length > 80 ? value[..80] + "…" : value;
}
