using FellowOakDicom;

namespace MuniDicom.Core.Dicom;

/// <summary>Default and "includefield=all" attribute sets per QIDO level (mirrors the Azure v2 conformance statement).</summary>
public static class QidoTags
{
    public static readonly DicomTag[] StudyDefault =
    [
        DicomTag.StudyDate, DicomTag.AccessionNumber, DicomTag.StudyDescription, DicomTag.ReferringPhysicianName,
        DicomTag.PatientName, DicomTag.PatientID, DicomTag.PatientBirthDate, DicomTag.StudyInstanceUID,
    ];

    public static readonly DicomTag[] StudyOther =
    [
        DicomTag.SpecificCharacterSet, DicomTag.StudyTime, DicomTag.InstanceAvailability, DicomTag.TimezoneOffsetFromUTC,
        DicomTag.AnatomicRegionsInStudyCodeSequence, DicomTag.ProcedureCodeSequence, DicomTag.NameOfPhysiciansReadingStudy,
        DicomTag.AdmittingDiagnosesDescription, DicomTag.ReferencedStudySequence, DicomTag.PatientAge, DicomTag.PatientSize,
        DicomTag.PatientWeight, DicomTag.Occupation, DicomTag.AdditionalPatientHistory, DicomTag.PatientSex, DicomTag.StudyID,
    ];

    public static readonly DicomTag[] SeriesDefault =
    [
        DicomTag.Modality, DicomTag.ManufacturerModelName, DicomTag.SeriesInstanceUID, DicomTag.PerformedProcedureStepStartDate,
    ];

    public static readonly DicomTag[] SeriesOther =
    [
        DicomTag.SpecificCharacterSet, DicomTag.TimezoneOffsetFromUTC, DicomTag.SeriesNumber, DicomTag.Laterality,
        DicomTag.SeriesDate, DicomTag.SeriesTime, DicomTag.SeriesDescription, DicomTag.PerformedProcedureStepStartTime,
        DicomTag.RequestAttributesSequence,
    ];

    public static readonly DicomTag[] InstanceDefault = [DicomTag.SOPInstanceUID];

    public static readonly DicomTag[] InstanceOther =
    [
        DicomTag.SpecificCharacterSet, DicomTag.SOPClassUID, DicomTag.InstanceAvailability, DicomTag.TimezoneOffsetFromUTC,
        DicomTag.InstanceNumber, DicomTag.Rows, DicomTag.Columns, DicomTag.BitsAllocated, DicomTag.NumberOfFrames,
    ];
}
