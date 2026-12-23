using System.Linq.Expressions;
using FellowOakDicom;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Indexing;
using MuniDicom.Core.Query;

namespace MuniDicom.Core.Services;

public sealed record QueryResult(IReadOnlyList<DicomDataset> Datasets, IReadOnlyList<string> ErroneousTags);

/// <summary>QIDO-RS search over the index database.</summary>
public sealed class QueryService(MuniDicomDbContext db, IOptions<MuniDicomOptions> options)
{
    private readonly DicomOptions _dicom = options.Value.Dicom;

    public async Task<QidoQuery> ParseAsync(QueryLevel level, string? studyUid, string? seriesUid, IEnumerable<KeyValuePair<string, string?>> parameters, CancellationToken ct)
    {
        var tags = await db.ExtendedQueryTags.AsNoTracking().ToListAsync(ct);
        return QidoQuery.Parse(level, studyUid, seriesUid, parameters, tags, _dicom.DefaultQueryLimit, _dicom.MaxQueryLimit);
    }

    public async Task<QueryResult> QueryAsync(string partitionName, QidoQuery query, CancellationToken ct)
    {
        var partition = await db.Partitions.AsNoTracking().FirstOrDefaultAsync(p => p.Name == partitionName, ct);
        if (partition is null)
        {
            return new QueryResult([], []);
        }

        var pk = partition.Key;
        var studies = db.Studies.AsNoTracking().Where(s => s.PartitionKey == pk);
        var series = db.Series.AsNoTracking().Where(s => s.PartitionKey == pk);
        var instances = db.Instances.AsNoTracking().Where(i => i.PartitionKey == pk);
        bool studyFiltered = false, seriesFiltered = false;
        var erroneous = new List<string>();

        foreach (var filter in query.Filters)
        {
            if (filter.Core is { } core)
            {
                switch (core.Level)
                {
                    case QueryLevel.Study:
                        studies = core.Kind == MatchKind.Modalities
                            ? ApplyModalities(studies, filter.Value)
                            : studies.Where(StudyPredicate(core, filter.Value, query.FuzzyMatching));
                        studyFiltered = true;
                        break;
                    case QueryLevel.Series:
                        series = series.Where(SeriesPredicate(core, filter.Value));
                        seriesFiltered = true;
                        break;
                    default:
                        instances = instances.Where(InstancePredicate(core, filter.Value));
                        break;
                }

                continue;
            }

            var tag = filter.ExtendedTag!;
            if (tag.ErrorCount > 0)
            {
                erroneous.Add(tag.Path);
            }

            var values = db.ExtendedQueryTagValues.AsNoTracking().Where(v => v.TagKey == tag.Key && v.PartitionKey == pk);
            values = values.Where(ExtendedValuePredicate(tag, filter.Value, query.FuzzyMatching));
            switch (tag.Level)
            {
                case QueryTagLevel.Study:
                    var studyKeys = values.Select(v => v.StudyKey);
                    studies = studies.Where(s => studyKeys.Contains(s.Key));
                    studyFiltered = true;
                    break;
                case QueryTagLevel.Series:
                    var seriesKeys = values.Select(v => v.SeriesKey!.Value);
                    series = series.Where(s => seriesKeys.Contains(s.Key));
                    seriesFiltered = true;
                    break;
                default:
                    var instanceKeys = values.Select(v => v.InstanceKey!.Value);
                    instances = instances.Where(i => instanceKeys.Contains(i.Key));
                    break;
            }
        }

        var results = query.Level switch
        {
            QueryLevel.Study => await QueryStudiesAsync(studies, query, ct),
            QueryLevel.Series => await QuerySeriesAsync(StudyScoped(series, studies, studyFiltered, query), query, ct),
            _ => await QueryInstancesAsync(InstanceScoped(instances, series, studies, studyFiltered, seriesFiltered, query), query, ct),
        };
        return new QueryResult(results, erroneous);
    }

    private IQueryable<SeriesEntity> StudyScoped(IQueryable<SeriesEntity> series, IQueryable<StudyEntity> studies, bool studyFiltered, QidoQuery query)
    {
        if (query.StudyInstanceUid is { } uid)
        {
            series = series.Where(s => s.Study!.StudyInstanceUid == uid);
        }

        if (studyFiltered)
        {
            var keys = studies.Select(s => s.Key);
            series = series.Where(s => keys.Contains(s.StudyKey));
        }

        return series;
    }

    private static IQueryable<InstanceEntity> InstanceScoped(
        IQueryable<InstanceEntity> instances,
        IQueryable<SeriesEntity> series,
        IQueryable<StudyEntity> studies,
        bool studyFiltered,
        bool seriesFiltered,
        QidoQuery query)
    {
        if (query.StudyInstanceUid is { } studyUid)
        {
            instances = instances.Where(i => i.StudyInstanceUid == studyUid);
        }

        if (query.SeriesInstanceUid is { } seriesUid)
        {
            instances = instances.Where(i => i.SeriesInstanceUid == seriesUid);
        }

        if (studyFiltered)
        {
            var keys = studies.Select(s => s.Key);
            instances = instances.Where(i => keys.Contains(i.StudyKey));
        }

        if (seriesFiltered)
        {
            var keys = series.Select(s => s.Key);
            instances = instances.Where(i => keys.Contains(i.SeriesKey));
        }

        return instances;
    }

    private async Task<List<DicomDataset>> QueryStudiesAsync(IQueryable<StudyEntity> studies, QidoQuery query, CancellationToken ct)
    {
        var page = await studies
            .OrderByDescending(s => s.Key)
            .Skip(query.Offset)
            .Take(query.Limit)
            .Select(s => new
            {
                s.Key,
                Metadata = db.Instances.Where(i => i.StudyKey == s.Key).OrderByDescending(i => i.Key).Select(i => i.MetadataJson).FirstOrDefault(),
                SeriesCount = db.Series.Count(se => se.StudyKey == s.Key),
                InstanceCount = db.Instances.Count(i => i.StudyKey == s.Key),
            })
            .ToListAsync(ct);

        var keys = page.Select(p => p.Key).ToList();
        var modalities = (await db.Series.AsNoTracking()
                .Where(se => keys.Contains(se.StudyKey) && se.Modality != null)
                .Select(se => new { se.StudyKey, se.Modality })
                .Distinct()
                .ToListAsync(ct))
            .GroupBy(x => x.StudyKey)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Modality!).OrderBy(m => m, StringComparer.Ordinal).ToArray());

        var tags = ResponseTags(query);
        var includeModalities = query.IncludeAll || tags.Contains(DicomTag.ModalitiesInStudy);
        var includeSeriesCount = query.IncludeAll || tags.Contains(DicomTag.NumberOfStudyRelatedSeries);
        var includeInstanceCount = query.IncludeAll || tags.Contains(DicomTag.NumberOfStudyRelatedInstances);

        return page.Where(p => p.Metadata is not null).Select(p =>
        {
            var ds = Project(DicomJson.Deserialize(p.Metadata!), tags);
            if (includeModalities && modalities.TryGetValue(p.Key, out var mods))
            {
                ds.AddOrUpdate(DicomTag.ModalitiesInStudy, mods);
            }

            if (includeSeriesCount)
            {
                ds.AddOrUpdate(DicomTag.NumberOfStudyRelatedSeries, p.SeriesCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (includeInstanceCount)
            {
                ds.AddOrUpdate(DicomTag.NumberOfStudyRelatedInstances, p.InstanceCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            return ds;
        }).ToList();
    }

    private async Task<List<DicomDataset>> QuerySeriesAsync(IQueryable<SeriesEntity> series, QidoQuery query, CancellationToken ct)
    {
        var page = await series
            .OrderByDescending(s => s.Key)
            .Skip(query.Offset)
            .Take(query.Limit)
            .Select(s => new
            {
                s.Key,
                Metadata = db.Instances.Where(i => i.SeriesKey == s.Key).OrderByDescending(i => i.Key).Select(i => i.MetadataJson).FirstOrDefault(),
                InstanceCount = db.Instances.Count(i => i.SeriesKey == s.Key),
            })
            .ToListAsync(ct);

        var tags = ResponseTags(query);
        var includeCount = query.IncludeAll || tags.Contains(DicomTag.NumberOfSeriesRelatedInstances);
        return page.Where(p => p.Metadata is not null).Select(p =>
        {
            var ds = Project(DicomJson.Deserialize(p.Metadata!), tags);
            if (includeCount)
            {
                ds.AddOrUpdate(DicomTag.NumberOfSeriesRelatedInstances, p.InstanceCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            return ds;
        }).ToList();
    }

    private async Task<List<DicomDataset>> QueryInstancesAsync(IQueryable<InstanceEntity> instances, QidoQuery query, CancellationToken ct)
    {
        var page = await instances
            .OrderByDescending(i => i.Key)
            .Skip(query.Offset)
            .Take(query.Limit)
            .Select(i => i.MetadataJson)
            .ToListAsync(ct);

        var tags = ResponseTags(query);
        return page.Select(json => Project(DicomJson.Deserialize(json), tags)).ToList();
    }

    private static HashSet<DicomTag> ResponseTags(QidoQuery query)
    {
        var tags = new HashSet<DicomTag>();
        void Add(IEnumerable<DicomTag> source) => tags.UnionWith(source);

        switch (query.Level)
        {
            case QueryLevel.Study:
                Add(QidoTags.StudyDefault);
                if (query.IncludeAll)
                {
                    Add(QidoTags.StudyOther);
                }

                break;
            case QueryLevel.Series:
                Add(QidoTags.SeriesDefault);
                tags.Add(DicomTag.StudyInstanceUID);
                if (query.IncludeAll)
                {
                    Add(QidoTags.SeriesOther);
                }

                if (query.StudyInstanceUid is null)
                {
                    Add(QidoTags.StudyDefault);
                    if (query.IncludeAll)
                    {
                        Add(QidoTags.StudyOther);
                    }
                }

                break;
            default:
                Add(QidoTags.InstanceDefault);
                tags.Add(DicomTag.StudyInstanceUID);
                tags.Add(DicomTag.SeriesInstanceUID);
                if (query.IncludeAll)
                {
                    Add(QidoTags.InstanceOther);
                }

                if (query.SeriesInstanceUid is null)
                {
                    Add(QidoTags.SeriesDefault);
                    if (query.IncludeAll)
                    {
                        Add(QidoTags.SeriesOther);
                    }
                }

                if (query.StudyInstanceUid is null)
                {
                    Add(QidoTags.StudyDefault);
                    if (query.IncludeAll)
                    {
                        Add(QidoTags.StudyOther);
                    }
                }

                break;
        }

        tags.UnionWith(query.IncludeFields);
        tags.UnionWith(query.Filters.Select(f => f.Tag));
        return tags;
    }

    private static DicomDataset Project(DicomDataset metadata, HashSet<DicomTag> tags)
    {
        var result = new DicomDataset().NotValidated();
        foreach (var item in metadata)
        {
            if (tags.Contains(item.Tag) || tags.Any(t => t.Group == item.Tag.Group && t.Element == item.Tag.Element))
            {
                result.Add(item);
            }
        }

        return result;
    }

    private static IQueryable<StudyEntity> ApplyModalities(IQueryable<StudyEntity> studies, string value)
    {
        var modalities = QidoQuery.SplitList(value).Select(m => m.ToUpperInvariant()).ToList();
        return studies.Where(s => s.Series.Any(se => se.Modality != null && modalities.Contains(se.Modality)));
    }

    private static Expression<Func<StudyEntity, bool>> StudyPredicate(CoreAttribute attr, string value, bool fuzzy)
    {
        if (attr.Tag == DicomTag.StudyInstanceUID)
        {
            return Predicates.In<StudyEntity>(s => s.StudyInstanceUid, UidList(value, "StudyInstanceUID"));
        }

        if (attr.Tag == DicomTag.PatientName)
        {
            return PersonName<StudyEntity>(s => s.PatientName, s => s.PatientNameWords, value, fuzzy);
        }

        if (attr.Tag == DicomTag.ReferringPhysicianName)
        {
            return PersonName<StudyEntity>(s => s.ReferringPhysicianName, s => s.ReferringPhysicianNameWords, value, fuzzy);
        }

        if (attr.Tag == DicomTag.PatientID)
        {
            return Text<StudyEntity>(s => s.PatientId, value);
        }

        if (attr.Tag == DicomTag.AccessionNumber)
        {
            return Text<StudyEntity>(s => s.AccessionNumber, value);
        }

        if (attr.Tag == DicomTag.StudyDescription)
        {
            return Text<StudyEntity>(s => s.StudyDescription, value);
        }

        if (attr.Tag == DicomTag.StudyDate)
        {
            return Date<StudyEntity>(s => s.StudyDate, value, "StudyDate");
        }

        return Date<StudyEntity>(s => s.PatientBirthDate, value, "PatientBirthDate");
    }

    private static Expression<Func<SeriesEntity, bool>> SeriesPredicate(CoreAttribute attr, string value)
    {
        if (attr.Tag == DicomTag.SeriesInstanceUID)
        {
            return Predicates.In<SeriesEntity>(s => s.SeriesInstanceUid, UidList(value, "SeriesInstanceUID"));
        }

        if (attr.Tag == DicomTag.Modality)
        {
            return Text<SeriesEntity>(s => s.Modality, value);
        }

        if (attr.Tag == DicomTag.ManufacturerModelName)
        {
            return Text<SeriesEntity>(s => s.ManufacturerModelName, value);
        }

        return Date<SeriesEntity>(s => s.PerformedProcedureStepStartDate, value, "PerformedProcedureStepStartDate");
    }

    private static Expression<Func<InstanceEntity, bool>> InstancePredicate(CoreAttribute attr, string value) =>
        attr.Tag == DicomTag.SOPInstanceUID
            ? Predicates.In<InstanceEntity>(i => i.SopInstanceUid, UidList(value, "SOPInstanceUID"))
            : Predicates.In<InstanceEntity>(i => i.SopClassUid, UidList(value, "SOPClassUID"));

    private static Expression<Func<ExtendedQueryTagValueEntity, bool>> ExtendedValuePredicate(ExtendedQueryTagEntity tag, string value, bool fuzzy)
    {
        var dicomTag = ExtendedQueryTagValueExtractor.ParseTag(tag.Path);
        if (ExtendedQueryTagValueExtractor.IsNumeric(tag.VR))
        {
            var parsed = ExtendedQueryTagValueExtractor.Validate(dicomTag, tag.VR, value, out var error);
            if (parsed?.Number is not { } number)
            {
                throw DicomServiceException.BadRequest(error ?? $"The value '{value}' is invalid for {tag.Path}.");
            }

            return v => v.NumberValue == number;
        }

        return tag.VR switch
        {
            "PN" => PersonName<ExtendedQueryTagValueEntity>(v => v.TextValue, v => v.Words, value, fuzzy),
            "DA" => Date<ExtendedQueryTagValueEntity>(v => v.TextValue, value, tag.Path),
            "DT" or "TM" => RawRange(value),
            "UI" => Predicates.In<ExtendedQueryTagValueEntity>(v => v.TextValue, UidList(value, tag.Path)),
            _ => Text<ExtendedQueryTagValueEntity>(v => v.TextValue, value),
        };
    }

    private static Expression<Func<ExtendedQueryTagValueEntity, bool>> RawRange(string value)
    {
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0)
        {
            return Predicates.Equal<ExtendedQueryTagValueEntity>(v => v.TextValue, value.Trim());
        }

        var from = value[..dash].Trim();
        var to = value[(dash + 1)..].Trim();
        if (from.Length == 0 && to.Length == 0)
        {
            throw DicomServiceException.BadRequest($"The range '{value}' is invalid.");
        }

        return Predicates.Range<ExtendedQueryTagValueEntity>(v => v.TextValue, from.Length == 0 ? null : from, to.Length == 0 ? null : to);
    }

    private static Expression<Func<T, bool>> PersonName<T>(Expression<Func<T, string?>> name, Expression<Func<T, string?>> words, string value, bool fuzzy)
    {
        if (fuzzy)
        {
            var tokens = DicomText.FuzzyTokens(value.Replace("*", string.Empty, StringComparison.Ordinal).Replace("?", string.Empty, StringComparison.Ordinal));
            if (tokens.Count == 0)
            {
                throw DicomServiceException.BadRequest("The fuzzy match value is empty.");
            }

            Expression<Func<T, bool>>? combined = null;
            foreach (var token in tokens)
            {
                var predicate = Predicates.Like(words, "% " + DicomText.EscapeLike(token) + "%");
                combined = combined is null ? predicate : And(combined, predicate);
            }

            return combined!;
        }

        var normalized = DicomText.NormalizePersonName(value) ?? string.Empty;
        return DicomText.HasWildcard(normalized)
            ? Predicates.Like(name, DicomText.WildcardToLike(normalized))
            : Predicates.Equal(name, normalized);
    }

    private static Expression<Func<T, bool>> Text<T>(Expression<Func<T, string?>> column, string value)
    {
        var normalized = DicomText.Normalize(value) ?? string.Empty;
        return DicomText.HasWildcard(normalized)
            ? Predicates.Like(column, DicomText.WildcardToLike(normalized))
            : Predicates.Equal(column, normalized);
    }

    private static Expression<Func<T, bool>> Date<T>(Expression<Func<T, string?>> column, string value, string name)
    {
        var (from, to) = QidoQuery.ParseDateRange(value, name);
        return from is not null && from == to ? Predicates.Equal(column, from) : Predicates.Range(column, from, to);
    }

    private static List<string> UidList(string value, string name)
    {
        var uids = QidoQuery.SplitList(value);
        if (uids.Count == 0)
        {
            throw DicomServiceException.BadRequest($"The value for '{name}' is empty.");
        }

        foreach (var uid in uids)
        {
            DicomIdentifierValidator.ValidateUid(uid, name);
        }

        return uids;
    }

    private static Expression<Func<T, bool>> And<T>(Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        var body = new ReplaceParameter(right.Parameters[0], left.Parameters[0]).Visit(right.Body);
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(left.Body, body), left.Parameters);
    }

    private sealed class ReplaceParameter(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
