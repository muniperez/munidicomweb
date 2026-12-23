namespace MuniDicom.Core.Data.Entities;

public sealed class PartitionEntity
{
    public int Key { get; set; }
    public required string Name { get; set; }
    public DateTime CreatedDate { get; set; }
}

public sealed class StudyEntity
{
    public long Key { get; set; }
    public int PartitionKey { get; set; }
    public required string StudyInstanceUid { get; set; }
    public string? PatientId { get; set; }
    public string? PatientName { get; set; }
    public string? PatientNameWords { get; set; }
    public string? PatientBirthDate { get; set; }
    public string? ReferringPhysicianName { get; set; }
    public string? ReferringPhysicianNameWords { get; set; }
    public string? StudyDate { get; set; }
    public string? StudyDescription { get; set; }
    public string? AccessionNumber { get; set; }
    public DateTime CreatedDate { get; set; }
    public DateTime LastUpdated { get; set; }
    public List<SeriesEntity> Series { get; set; } = [];
}

public sealed class SeriesEntity
{
    public long Key { get; set; }
    public long StudyKey { get; set; }
    public int PartitionKey { get; set; }
    public required string SeriesInstanceUid { get; set; }
    public string? Modality { get; set; }
    public string? PerformedProcedureStepStartDate { get; set; }
    public string? ManufacturerModelName { get; set; }
    public DateTime CreatedDate { get; set; }
    public DateTime LastUpdated { get; set; }
    public StudyEntity? Study { get; set; }
}

public sealed class InstanceEntity
{
    public long Key { get; set; }
    public long StudyKey { get; set; }
    public long SeriesKey { get; set; }
    public int PartitionKey { get; set; }
    public required string StudyInstanceUid { get; set; }
    public required string SeriesInstanceUid { get; set; }
    public required string SopInstanceUid { get; set; }
    public required string SopClassUid { get; set; }
    public int? InstanceNumber { get; set; }

    /// <summary>Version (watermark) of the current blob.</summary>
    public long Version { get; set; }

    /// <summary>Version of the original blob kept after a bulk update, if any.</summary>
    public long? OriginalVersion { get; set; }

    public required string TransferSyntaxUid { get; set; }
    public int NumberOfFrames { get; set; }
    public bool HasPixelData { get; set; }
    public long ContentLength { get; set; }

    /// <summary>dicom+json metadata (bulk data omitted) of the current version.</summary>
    public required string MetadataJson { get; set; }

    public DateTime CreatedDate { get; set; }
    public DateTime LastUpdated { get; set; }
}

public enum ChangeFeedAction
{
    Create = 0,
    Delete = 1,
    Update = 2,
}

public sealed class ChangeFeedEntity
{
    public long Sequence { get; set; }
    public DateTime Timestamp { get; set; }
    public ChangeFeedAction Action { get; set; }
    public int PartitionKey { get; set; }
    public required string PartitionName { get; set; }
    public required string StudyInstanceUid { get; set; }
    public required string SeriesInstanceUid { get; set; }
    public required string SopInstanceUid { get; set; }
    public long Version { get; set; }
}

public sealed class OperationEntity
{
    public Guid Id { get; set; }
    public required string Type { get; set; }
    public required string Status { get; set; }
    public int PercentComplete { get; set; }
    public DateTime CreatedTime { get; set; }
    public DateTime LastUpdatedTime { get; set; }
    public string? InputJson { get; set; }
    public string? ResultsJson { get; set; }
    public string? ResourcesJson { get; set; }
}

public enum QueryTagLevel
{
    Instance = 0,
    Series = 1,
    Study = 2,
}

public enum ExtendedQueryTagStatus
{
    Adding = 0,
    Ready = 1,
    Deleting = 2,
}

public enum QueryStatus
{
    Disabled = 0,
    Enabled = 1,
}

public sealed class ExtendedQueryTagEntity
{
    public int Key { get; set; }
    public required string Path { get; set; }
    public required string VR { get; set; }
    public string? PrivateCreator { get; set; }
    public QueryTagLevel Level { get; set; }
    public ExtendedQueryTagStatus Status { get; set; }
    public QueryStatus QueryStatus { get; set; }
    public int ErrorCount { get; set; }
    public Guid? OperationId { get; set; }
    public DateTime CreatedTime { get; set; }
}

public sealed class ExtendedQueryTagValueEntity
{
    public long Key { get; set; }
    public int TagKey { get; set; }
    public int PartitionKey { get; set; }
    public QueryTagLevel Level { get; set; }
    public long StudyKey { get; set; }
    public long? SeriesKey { get; set; }
    public long? InstanceKey { get; set; }

    /// <summary>Normalised text value (strings, PN, dates, times).</summary>
    public string? TextValue { get; set; }

    /// <summary>Word list for fuzzy PN matching.</summary>
    public string? Words { get; set; }

    public double? NumberValue { get; set; }
}

public sealed class ExtendedQueryTagErrorEntity
{
    public long Key { get; set; }
    public int TagKey { get; set; }
    public int PartitionKey { get; set; }
    public required string StudyInstanceUid { get; set; }
    public required string SeriesInstanceUid { get; set; }
    public required string SopInstanceUid { get; set; }
    public DateTime CreatedTime { get; set; }
    public required string ErrorMessage { get; set; }
}

public sealed class WorkitemEntity
{
    public long Key { get; set; }
    public int PartitionKey { get; set; }
    public required string WorkitemUid { get; set; }
    public required string ProcedureStepState { get; set; }
    public string? TransactionUid { get; set; }
    public string? PatientName { get; set; }
    public string? PatientNameWords { get; set; }
    public string? PatientId { get; set; }
    public string? StudyInstanceUid { get; set; }
    public string? ScheduledProcedureStepStartDateTime { get; set; }
    public string? AccessionNumber { get; set; }
    public string? RequestedProcedureId { get; set; }
    public string? ScheduledStationNameCode { get; set; }
    public string? ScheduledStationClassCode { get; set; }
    public string? ScheduledStationGeographicLocationCode { get; set; }
    public required string DatasetJson { get; set; }
    public DateTime CreatedDate { get; set; }
    public DateTime LastUpdated { get; set; }
}
