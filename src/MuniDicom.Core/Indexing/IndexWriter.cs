using FellowOakDicom;
using Microsoft.EntityFrameworkCore;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;

namespace MuniDicom.Core.Indexing;

/// <summary>Writes study/series/instance index rows and extended query tag values inside the caller's transaction.</summary>
internal static class IndexWriter
{
    public static async Task<StudyEntity> UpsertStudyAsync(MuniDicomDbContext db, int partitionKey, IndexedInstance x, DateTime now, CancellationToken ct)
    {
        var study = await db.Studies.FirstOrDefaultAsync(s => s.PartitionKey == partitionKey && s.StudyInstanceUid == x.StudyInstanceUid, ct);
        if (study is null)
        {
            study = new StudyEntity { PartitionKey = partitionKey, StudyInstanceUid = x.StudyInstanceUid, CreatedDate = now };
            db.Studies.Add(study);
        }

        study.PatientId = x.PatientId;
        study.PatientName = x.PatientName;
        study.PatientNameWords = x.PatientNameWords;
        study.PatientBirthDate = x.PatientBirthDate;
        study.ReferringPhysicianName = x.ReferringPhysicianName;
        study.ReferringPhysicianNameWords = x.ReferringPhysicianNameWords;
        study.StudyDate = x.StudyDate;
        study.StudyDescription = x.StudyDescription;
        study.AccessionNumber = x.AccessionNumber;
        study.LastUpdated = now;
        await db.SaveChangesAsync(ct);
        return study;
    }

    public static async Task<SeriesEntity> UpsertSeriesAsync(MuniDicomDbContext db, StudyEntity study, IndexedInstance x, DateTime now, CancellationToken ct)
    {
        var series = await db.Series.FirstOrDefaultAsync(s => s.StudyKey == study.Key && s.SeriesInstanceUid == x.SeriesInstanceUid, ct);
        if (series is null)
        {
            series = new SeriesEntity { StudyKey = study.Key, PartitionKey = study.PartitionKey, SeriesInstanceUid = x.SeriesInstanceUid, CreatedDate = now };
            db.Series.Add(series);
        }

        series.Modality = x.Modality;
        series.PerformedProcedureStepStartDate = x.PerformedProcedureStepStartDate;
        series.ManufacturerModelName = x.ManufacturerModelName;
        series.LastUpdated = now;
        await db.SaveChangesAsync(ct);
        return series;
    }

    public static void ApplyInstance(InstanceEntity instance, IndexedInstance x, string metadataJson, long version, string transferSyntaxUid, long contentLength, DateTime now)
    {
        instance.SopClassUid = x.SopClassUid;
        instance.InstanceNumber = x.InstanceNumber;
        instance.Version = version;
        instance.TransferSyntaxUid = transferSyntaxUid;
        instance.NumberOfFrames = x.NumberOfFrames;
        instance.HasPixelData = x.HasPixelData;
        instance.ContentLength = contentLength;
        instance.MetadataJson = metadataJson;
        instance.LastUpdated = now;
    }

    /// <summary>Re-computes extended query tag values for one instance. Returns validation messages.</summary>
    public static async Task<List<string>> WriteExtendedQueryTagValuesAsync(
        MuniDicomDbContext db,
        IReadOnlyList<ExtendedQueryTagEntity> tags,
        DicomDataset dataset,
        InstanceEntity instance,
        CancellationToken ct)
    {
        var warnings = new List<string>();
        if (tags.Count == 0)
        {
            return warnings;
        }

        var extracted = new List<(ExtendedQueryTagEntity Tag, ExtendedQueryTagValueExtractor.ExtractedValue? Value)>();
        foreach (var tag in tags)
        {
            var value = ExtendedQueryTagValueExtractor.Extract(dataset, tag, out var error);
            if (error is not null)
            {
                warnings.Add(error);
            }

            extracted.Add((tag, value));
        }

        // Instance values are always replaced; study/series values follow "latest wins" but are not erased by an
        // instance that simply does not carry the attribute.
        var replaceKeys = extracted.Where(e => e.Tag.Level == QueryTagLevel.Instance || e.Value is not null).Select(e => e.Tag.Key).ToList();
        var stale = await db.ExtendedQueryTagValues
            .Where(v => replaceKeys.Contains(v.TagKey) && (
                (v.Level == QueryTagLevel.Instance && v.InstanceKey == instance.Key) ||
                (v.Level == QueryTagLevel.Series && v.SeriesKey == instance.SeriesKey) ||
                (v.Level == QueryTagLevel.Study && v.StudyKey == instance.StudyKey)))
            .ToListAsync(ct);
        db.ExtendedQueryTagValues.RemoveRange(stale);

        foreach (var (tag, value) in extracted)
        {
            if (value is null)
            {
                continue;
            }

            db.ExtendedQueryTagValues.Add(new ExtendedQueryTagValueEntity
            {
                TagKey = tag.Key,
                PartitionKey = instance.PartitionKey,
                Level = tag.Level,
                StudyKey = instance.StudyKey,
                SeriesKey = tag.Level == QueryTagLevel.Study ? null : instance.SeriesKey,
                InstanceKey = tag.Level == QueryTagLevel.Instance ? instance.Key : null,
                TextValue = value.Text,
                Words = value.Words,
                NumberValue = value.Number,
            });
        }

        await db.SaveChangesAsync(ct);
        return warnings;
    }
}
