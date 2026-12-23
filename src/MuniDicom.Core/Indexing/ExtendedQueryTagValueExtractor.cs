using System.Globalization;
using FellowOakDicom;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Dicom;

namespace MuniDicom.Core.Indexing;

/// <summary>Extracts and validates the indexed value of an extended query tag from a dataset.</summary>
public static class ExtendedQueryTagValueExtractor
{
    public static readonly HashSet<string> SupportedVrs =
        ["AE", "AS", "CS", "DA", "DS", "DT", "FD", "FL", "IS", "LO", "PN", "SH", "SL", "SS", "TM", "UI", "UL", "US"];

    private static readonly HashSet<string> NumericVrs = ["DS", "FD", "FL", "IS", "SL", "SS", "UL", "US"];

    public sealed record ExtractedValue(string? Text, string? Words, double? Number);

    public static DicomTag ParseTag(string path)
    {
        var group = ushort.Parse(path.AsSpan(0, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var element = ushort.Parse(path.AsSpan(4, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new DicomTag(group, element);
    }

    public static bool IsNumeric(string vr) => NumericVrs.Contains(vr);

    /// <summary>Returns null value when the attribute is absent; sets <paramref name="error"/> when it fails validation.</summary>
    public static ExtractedValue? Extract(DicomDataset dataset, ExtendedQueryTagEntity tag, out string? error)
    {
        error = null;
        var dicomTag = ParseTag(tag.Path);
        var item = dataset.FirstOrDefault(i => i.Tag.Group == dicomTag.Group && i.Tag.Element == dicomTag.Element);
        if (item is null)
        {
            return null;
        }

        if (!string.Equals(item.ValueRepresentation.Code, tag.VR, StringComparison.Ordinal))
        {
            error = $"DICOM100: {dicomTag} - The extended query tag VR {tag.VR} does not match the attribute VR {item.ValueRepresentation.Code}.";
            return null;
        }

        string? raw;
        try
        {
            raw = item is DicomElement element && element.Count > 0 ? DicomText.Clean(element.Get<string>(0)) : null;
        }
        catch (Exception)
        {
            error = $"DICOM100: {dicomTag} - The value could not be read.";
            return null;
        }

        if (raw is null)
        {
            return null;
        }

        return Validate(dicomTag, tag.VR, raw, out error);
    }

    /// <summary>Validates and normalises a single (query or stored) value for the given VR.</summary>
    public static ExtractedValue? Validate(DicomTag dicomTag, string vr, string raw, out string? error)
    {
        error = null;
        if (NumericVrs.Contains(vr))
        {
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                return new ExtractedValue(null, null, number);
            }

            error = $"DICOM100: {dicomTag} - Content \"{raw}\" does not validate VR {vr}: value is not a number.";
            return null;
        }

        int? maxLength = vr switch
        {
            "AE" => 16,
            "AS" => 4,
            "CS" => 16,
            "DA" => 8,
            "LO" => 64,
            "SH" => 16,
            "UI" => 64,
            "DT" => 26,
            "TM" => 14,
            _ => null,
        };
        if (maxLength is not null && raw.Length > maxLength)
        {
            error = $"DICOM100: {dicomTag} - Content \"{raw}\" does not validate VR {vr}: value exceeds maximum length of {maxLength} characters.";
            return null;
        }

        switch (vr)
        {
            case "DA" when !DicomText.IsValidDate(raw):
                error = $"DICOM100: {dicomTag} - Content \"{raw}\" does not validate VR DA: one of the date values does not match the pattern YYYYMMDD";
                return null;
            case "UI" when !DicomIdentifierValidator.IsValidUid(raw):
                error = $"DICOM100: {dicomTag} - Content \"{raw}\" does not validate VR UI: value is not a valid UID.";
                return null;
            case "PN":
                return new ExtractedValue(DicomText.NormalizePersonName(raw), DicomText.PersonNameWords(raw), null);
            case "DA" or "DT" or "TM" or "UI":
                return new ExtractedValue(raw, null, null);
            default:
                return new ExtractedValue(DicomText.Normalize(raw), null, null);
        }
    }
}
