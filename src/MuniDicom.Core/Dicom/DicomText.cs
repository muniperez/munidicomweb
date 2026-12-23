using System.Globalization;
using System.Text;
using FellowOakDicom;

namespace MuniDicom.Core.Dicom;

/// <summary>Normalisation helpers used for index columns so matching is portable across database providers.</summary>
public static class DicomText
{
    private static readonly char[] NameSeparators = ['^', '=', ' ', ',', '\t'];

    /// <summary>Trim padding and upper-case (case-insensitive matching).</summary>
    public static string? Normalize(string? value)
    {
        var trimmed = Clean(value);
        return trimmed is null ? null : trimmed.ToUpperInvariant();
    }

    /// <summary>Like <see cref="Normalize"/> but also strips diacritics (PN matching is accent-insensitive).</summary>
    public static string? NormalizePersonName(string? value)
    {
        var trimmed = Clean(value);
        return trimmed is null ? null : RemoveDiacritics(trimmed).ToUpperInvariant();
    }

    /// <summary>Space-delimited word list (with leading/trailing space) used for fuzzy prefix matching.</summary>
    public static string? PersonNameWords(string? value)
    {
        var normalized = NormalizePersonName(value);
        if (normalized is null)
        {
            return null;
        }

        var words = normalized.Split(NameSeparators, StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? null : " " + string.Join(' ', words) + " ";
    }

    public static IReadOnlyList<string> FuzzyTokens(string query)
    {
        var normalized = NormalizePersonName(query) ?? string.Empty;
        return normalized.Split(NameSeparators, StringSplitOptions.RemoveEmptyEntries);
    }

    public static string? Clean(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var trimmed = value.Trim().Trim('\0').Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    public static string RemoveDiacritics(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Returns the first value of a string element, or null when missing/empty.</summary>
    public static string? GetString(DicomDataset dataset, DicomTag tag)
    {
        try
        {
            return dataset.TryGetString(tag, out var value) ? Clean(value) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string? GetFirstValue(DicomDataset dataset, DicomTag tag)
    {
        try
        {
            if (dataset.TryGetValues<string>(tag, out var values) && values.Length > 0)
            {
                return Clean(values[0]);
            }
        }
        catch (Exception)
        {
            // fall through
        }

        return GetString(dataset, tag);
    }

    /// <summary>Validates a DA value (YYYYMMDD).</summary>
    public static bool IsValidDate(string value) =>
        value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>Escapes a literal for a SQL LIKE pattern using '\' as the escape character.</summary>
    public static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    /// <summary>Converts a DICOM wildcard pattern (* and ?) into an escaped SQL LIKE pattern.</summary>
    public static string WildcardToLike(string value)
    {
        var sb = new StringBuilder(value.Length + 4);
        foreach (var c in value)
        {
            sb.Append(c switch
            {
                '*' => "%",
                '?' => "_",
                '%' => "\\%",
                '_' => "\\_",
                '\\' => "\\\\",
                _ => c.ToString(),
            });
        }

        return sb.ToString();
    }

    public static bool HasWildcard(string value) => value.Contains('*') || value.Contains('?');
}
