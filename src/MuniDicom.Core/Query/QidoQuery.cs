using System.Globalization;
using FellowOakDicom;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Indexing;

namespace MuniDicom.Core.Query;

public enum QueryLevel
{
    Study = 2,
    Series = 1,
    Instance = 0,
}

public enum MatchKind
{
    Uid,
    Date,
    PersonName,
    Text,
    Modalities,
}

/// <summary>A natively indexed (core) searchable attribute.</summary>
public sealed record CoreAttribute(DicomTag Tag, QueryLevel Level, MatchKind Kind);

public sealed record QueryFilter(DicomTag Tag, string Value, CoreAttribute? Core, ExtendedQueryTagEntity? ExtendedTag);

/// <summary>Parsed QIDO-RS request.</summary>
public sealed class QidoQuery
{
    public static readonly IReadOnlyList<CoreAttribute> CoreAttributes =
    [
        new(DicomTag.StudyInstanceUID, QueryLevel.Study, MatchKind.Uid),
        new(DicomTag.PatientName, QueryLevel.Study, MatchKind.PersonName),
        new(DicomTag.PatientID, QueryLevel.Study, MatchKind.Text),
        new(DicomTag.PatientBirthDate, QueryLevel.Study, MatchKind.Date),
        new(DicomTag.AccessionNumber, QueryLevel.Study, MatchKind.Text),
        new(DicomTag.ReferringPhysicianName, QueryLevel.Study, MatchKind.PersonName),
        new(DicomTag.StudyDate, QueryLevel.Study, MatchKind.Date),
        new(DicomTag.StudyDescription, QueryLevel.Study, MatchKind.Text),
        new(DicomTag.ModalitiesInStudy, QueryLevel.Study, MatchKind.Modalities),
        new(DicomTag.SeriesInstanceUID, QueryLevel.Series, MatchKind.Uid),
        new(DicomTag.Modality, QueryLevel.Series, MatchKind.Text),
        new(DicomTag.PerformedProcedureStepStartDate, QueryLevel.Series, MatchKind.Date),
        new(DicomTag.ManufacturerModelName, QueryLevel.Series, MatchKind.Text),
        new(DicomTag.SOPInstanceUID, QueryLevel.Instance, MatchKind.Uid),
        new(DicomTag.SOPClassUID, QueryLevel.Instance, MatchKind.Uid),
    ];

    public required QueryLevel Level { get; init; }
    public string? StudyInstanceUid { get; init; }
    public string? SeriesInstanceUid { get; init; }
    public List<QueryFilter> Filters { get; } = [];
    public HashSet<DicomTag> IncludeFields { get; } = [];
    public bool IncludeAll { get; set; }
    public bool FuzzyMatching { get; set; }
    public int Limit { get; set; }
    public int Offset { get; set; }

    public static QidoQuery Parse(
        QueryLevel level,
        string? studyUid,
        string? seriesUid,
        IEnumerable<KeyValuePair<string, string?>> parameters,
        IReadOnlyList<ExtendedQueryTagEntity> extendedTags,
        int defaultLimit,
        int maxLimit)
    {
        var query = new QidoQuery
        {
            Level = level,
            StudyInstanceUid = studyUid is null ? null : DicomIdentifierValidator.ValidateUid(studyUid, "StudyInstanceUID"),
            SeriesInstanceUid = seriesUid is null ? null : DicomIdentifierValidator.ValidateUid(seriesUid, "SeriesInstanceUID"),
            Limit = defaultLimit,
        };

        var seen = new HashSet<DicomTag>();
        foreach (var (rawKey, rawValue) in parameters)
        {
            var key = rawKey.Trim();
            var value = rawValue ?? string.Empty;
            switch (key.ToLowerInvariant())
            {
                case "limit":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var limit) || limit < 1 || limit > maxLimit)
                    {
                        throw DicomServiceException.BadRequest($"The limit must be between 1 and {maxLimit}.");
                    }

                    query.Limit = limit;
                    continue;
                case "offset":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset) || offset < 0)
                    {
                        throw DicomServiceException.BadRequest("The offset must be a non-negative integer.");
                    }

                    query.Offset = offset;
                    continue;
                case "fuzzymatching":
                    if (!bool.TryParse(value, out var fuzzy))
                    {
                        throw DicomServiceException.BadRequest("The fuzzymatching parameter must be 'true' or 'false'.");
                    }

                    query.FuzzyMatching = fuzzy;
                    continue;
                case "includefield":
                    foreach (var field in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (field.Equals("all", StringComparison.OrdinalIgnoreCase))
                        {
                            query.IncludeAll = true;
                        }
                        else
                        {
                            query.IncludeFields.Add(ParseAttributeId(field) ?? throw DicomServiceException.BadRequest($"The field '{field}' in includefield is invalid."));
                        }
                    }

                    continue;
            }

            var tag = ParseAttributeId(key) ?? throw DicomServiceException.BadRequest($"The query parameter '{key}' is invalid.");
            if (string.IsNullOrWhiteSpace(value))
            {
                throw DicomServiceException.BadRequest($"The query parameter '{key}' cannot have an empty value.");
            }

            if (!seen.Add(tag))
            {
                throw DicomServiceException.BadRequest($"The query parameter '{key}' is specified more than once.");
            }

            var core = CoreAttributes.FirstOrDefault(a => a.Tag == tag);
            if (core is not null)
            {
                if (core.Level < level)
                {
                    throw DicomServiceException.BadRequest($"The attribute '{key}' is not supported for searching at this level.");
                }

                query.Filters.Add(new QueryFilter(tag, value, core, null));
                continue;
            }

            var extended = extendedTags.FirstOrDefault(t => ExtendedQueryTagValueExtractor.ParseTag(t.Path) == tag);
            if (extended is null)
            {
                throw DicomServiceException.BadRequest($"The attribute '{key}' is not supported for searching.");
            }

            if (extended.Status != ExtendedQueryTagStatus.Ready || extended.QueryStatus != QueryStatus.Enabled)
            {
                throw DicomServiceException.BadRequest($"The extended query tag '{extended.Path}' is not enabled for querying.");
            }

            if ((QueryLevel)(int)extended.Level < level)
            {
                throw DicomServiceException.BadRequest($"The attribute '{key}' is not supported for searching at this level.");
            }

            query.Filters.Add(new QueryFilter(tag, value, null, extended));
        }

        return query;
    }

    /// <summary>Parses an attribute ID given as 8 hex digits (gggg eeee) or a dictionary keyword.</summary>
    public static DicomTag? ParseAttributeId(string id)
    {
        id = id.Trim();
        if (id.Length == 8 && uint.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return new DicomTag((ushort)(value >> 16), (ushort)(value & 0xFFFF));
        }

        try
        {
            var tag = DicomDictionary.Default[id];
            if (tag is not null)
            {
                return tag;
            }
        }
        catch (Exception)
        {
            // Unknown keyword.
        }

        var core = CoreAttributes.FirstOrDefault(a => string.Equals(a.Tag.DictionaryEntry.Keyword, id, StringComparison.OrdinalIgnoreCase));
        return core?.Tag;
    }

    public static (string? From, string? To) ParseDateRange(string value, string name)
    {
        string? from;
        string? to;
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0)
        {
            from = to = value;
        }
        else
        {
            from = value[..dash].Trim();
            to = value[(dash + 1)..].Trim();
            from = from.Length == 0 ? null : from;
            to = to.Length == 0 ? null : to;
        }

        if ((from is null && to is null) || (from is not null && !DicomText.IsValidDate(from)) || (to is not null && !DicomText.IsValidDate(to)))
        {
            throw DicomServiceException.BadRequest($"The value '{value}' for '{name}' is not a valid date or date range (YYYYMMDD[-YYYYMMDD]).");
        }

        return (from, to);
    }

    public static List<string> SplitList(string value) =>
        value.Split([',', '\\'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
