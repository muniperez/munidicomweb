using FellowOakDicom;
using MuniDicom.Core.Dicom;

namespace MuniDicom.Core.Indexing;

/// <summary>Normalised, queryable attributes extracted from one DICOM instance.</summary>
public sealed class IndexedInstance
{
    public required string StudyInstanceUid { get; init; }
    public required string SeriesInstanceUid { get; init; }
    public required string SopInstanceUid { get; init; }
    public required string SopClassUid { get; init; }

    public string? PatientId { get; init; }
    public string? PatientName { get; init; }
    public string? PatientNameWords { get; init; }
    public string? PatientBirthDate { get; init; }
    public string? ReferringPhysicianName { get; init; }
    public string? ReferringPhysicianNameWords { get; init; }
    public string? StudyDate { get; init; }
    public string? StudyDescription { get; init; }
    public string? AccessionNumber { get; init; }

    public string? Modality { get; init; }
    public string? PerformedProcedureStepStartDate { get; init; }
    public string? ManufacturerModelName { get; init; }

    public int? InstanceNumber { get; init; }
    public int NumberOfFrames { get; init; }
    public bool HasPixelData { get; init; }

    public List<string> Warnings { get; } = [];

    public static IndexedInstance Extract(DicomDataset ds, string studyUid, string seriesUid, string sopUid, string sopClassUid)
    {
        var warnings = new List<string>();
        var instance = new IndexedInstance
        {
            StudyInstanceUid = studyUid,
            SeriesInstanceUid = seriesUid,
            SopInstanceUid = sopUid,
            SopClassUid = sopClassUid,
            PatientId = DicomText.Normalize(DicomText.GetString(ds, DicomTag.PatientID)),
            PatientName = DicomText.NormalizePersonName(DicomText.GetString(ds, DicomTag.PatientName)),
            PatientNameWords = DicomText.PersonNameWords(DicomText.GetString(ds, DicomTag.PatientName)),
            PatientBirthDate = Date(ds, DicomTag.PatientBirthDate, warnings),
            ReferringPhysicianName = DicomText.NormalizePersonName(DicomText.GetString(ds, DicomTag.ReferringPhysicianName)),
            ReferringPhysicianNameWords = DicomText.PersonNameWords(DicomText.GetString(ds, DicomTag.ReferringPhysicianName)),
            StudyDate = Date(ds, DicomTag.StudyDate, warnings),
            StudyDescription = DicomText.Normalize(DicomText.GetString(ds, DicomTag.StudyDescription)),
            AccessionNumber = DicomText.Normalize(DicomText.GetString(ds, DicomTag.AccessionNumber)),
            Modality = DicomText.Normalize(DicomText.GetFirstValue(ds, DicomTag.Modality)),
            PerformedProcedureStepStartDate = Date(ds, DicomTag.PerformedProcedureStepStartDate, warnings),
            ManufacturerModelName = DicomText.Normalize(DicomText.GetString(ds, DicomTag.ManufacturerModelName)),
            InstanceNumber = Int(ds, DicomTag.InstanceNumber),
            HasPixelData = ds.Contains(DicomTag.PixelData),
            NumberOfFrames = ds.Contains(DicomTag.PixelData) ? Math.Max(1, Int(ds, DicomTag.NumberOfFrames) ?? 1) : 0,
        };
        instance.Warnings.AddRange(warnings);
        return instance;
    }

    private static string? Date(DicomDataset ds, DicomTag tag, List<string> warnings)
    {
        var value = DicomText.GetString(ds, tag);
        if (value is null)
        {
            return null;
        }

        if (DicomText.IsValidDate(value))
        {
            return value;
        }

        warnings.Add($"DICOM100: {tag} - Content \"{value}\" does not validate VR DA: one of the date values does not match the pattern YYYYMMDD");
        return null;
    }

    private static int? Int(DicomDataset ds, DicomTag tag)
    {
        var value = DicomText.GetString(ds, tag);
        return value is not null && int.TryParse(value.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var i) ? i : null;
    }
}
