using System.Globalization;
using MuniDicom.Core.Dicom;

namespace MuniDicom.Core.Storage;

/// <summary>Builds object keys. All segments are validated so keys can never escape their prefix.</summary>
public static class BlobKeys
{
    public static string Instance(string partitionName, string studyUid, string seriesUid, string sopUid, long version)
    {
        DicomIdentifierValidator.ValidatePartitionName(partitionName);
        DicomIdentifierValidator.ValidateUid(studyUid, "StudyInstanceUID");
        DicomIdentifierValidator.ValidateUid(seriesUid, "SeriesInstanceUID");
        DicomIdentifierValidator.ValidateUid(sopUid, "SOPInstanceUID");
        return string.Create(CultureInfo.InvariantCulture, $"{partitionName}/{studyUid}/{seriesUid}/{sopUid}/{version}.dcm");
    }

    /// <summary>Rejects keys with empty, '.', '..' segments, backslashes or rooted paths.</summary>
    public static void EnsureSafe(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.StartsWith('/') || key.Contains('\\') || key.Contains('\0'))
        {
            throw new ArgumentException("Invalid blob key.", nameof(key));
        }

        foreach (var segment in key.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
            {
                throw new ArgumentException("Invalid blob key.", nameof(key));
            }
        }
    }
}
