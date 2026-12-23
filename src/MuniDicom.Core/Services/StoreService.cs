using FellowOakDicom;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Indexing;
using MuniDicom.Core.Storage;

namespace MuniDicom.Core.Services;

/// <summary>Outcome of storing one instance (one STOW-RS part).</summary>
public sealed record StoreInstanceResult(
    string? SopClassUid,
    string? SopInstanceUid,
    string? StudyInstanceUid,
    string? SeriesInstanceUid,
    ushort? FailureCode,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors)
{
    public bool Succeeded => FailureCode is null;
}

public static class StoreFailureCodes
{
    public const ushort ProcessingFailure = 272;
    public const ushort ValidationFailure = 43264;
    public const ushort MismatchStudyInstanceUid = 43265;
    public const ushort SopInstanceAlreadyExists = 45070;
    public const ushort PendingSopInstance = 45071;
    public const ushort ValidationWarning = 1;
}

/// <summary>STOW-RS: validates, persists and indexes DICOM instances.</summary>
public sealed class StoreService(
    MuniDicomDbContext db,
    IBlobStore blobs,
    PartitionService partitions,
    DatabaseWriteGate gate,
    TempFiles tempFiles,
    ILogger<StoreService> logger)
{
    /// <summary>Stores one instance read from a seekable, writable spool stream owned by the caller.</summary>
    public async Task<StoreInstanceResult> StoreAsync(string partitionName, string? requiredStudyUid, Stream stream, bool upsert, CancellationToken ct)
    {
        DicomFile file;
        try
        {
            stream.Position = 0;
            file = await DicomFile.OpenAsync(stream, FileReadOption.ReadLargeOnDemand);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Unable to parse uploaded DICOM part");
            return Failure(null, null, null, null, StoreFailureCodes.ValidationFailure, "DICOM100: The DICOM file could not be parsed.");
        }

        var ds = file.Dataset;
        var studyUid = DicomText.GetString(ds, DicomTag.StudyInstanceUID);
        var seriesUid = DicomText.GetString(ds, DicomTag.SeriesInstanceUID);
        var sopUid = DicomText.GetString(ds, DicomTag.SOPInstanceUID);
        var sopClassUid = DicomText.GetString(ds, DicomTag.SOPClassUID);

        var errors = new List<string>();
        ValidateRequiredUid(DicomTag.StudyInstanceUID, studyUid, errors);
        ValidateRequiredUid(DicomTag.SeriesInstanceUID, seriesUid, errors);
        ValidateRequiredUid(DicomTag.SOPInstanceUID, sopUid, errors);
        ValidateRequiredUid(DicomTag.SOPClassUID, sopClassUid, errors);
        if (errors.Count > 0)
        {
            return new StoreInstanceResult(sopClassUid, sopUid, studyUid, seriesUid, StoreFailureCodes.ValidationFailure, [], errors);
        }

        if (requiredStudyUid is not null && !string.Equals(requiredStudyUid, studyUid, StringComparison.Ordinal))
        {
            return Failure(sopClassUid, sopUid, studyUid, seriesUid, StoreFailureCodes.MismatchStudyInstanceUid,
                $"DICOM100: (0020,000d) - The StudyInstanceUID '{studyUid}' does not match the StudyInstanceUID '{requiredStudyUid}' in the request.");
        }

        var indexed = IndexedInstance.Extract(ds, studyUid!, seriesUid!, sopUid!, sopClassUid!);
        var partition = await partitions.GetOrCreateAsync(partitionName, ct);

        var exists = await db.Instances.AsNoTracking().AnyAsync(
            i => i.PartitionKey == partition.Key && i.StudyInstanceUid == studyUid && i.SeriesInstanceUid == seriesUid && i.SopInstanceUid == sopUid, ct);
        if (exists && !upsert)
        {
            return Failure(sopClassUid, sopUid, studyUid, seriesUid, StoreFailureCodes.SopInstanceAlreadyExists,
                "DICOM100: The DICOM instance already exists.");
        }

        string metadataJson;
        try
        {
            metadataJson = MetadataBuilder.BuildJson(ds);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to build metadata for instance {SopInstanceUid}", sopUid);
            return Failure(sopClassUid, sopUid, studyUid, seriesUid, StoreFailureCodes.ValidationFailure, "DICOM100: The DICOM metadata could not be serialized.");
        }

        var transferSyntax = file.FileMetaInfo?.TransferSyntax ?? ds.InternalTransferSyntax;
        var version = VersionGenerator.Next();
        var key = BlobKeys.Instance(partition.Name, studyUid!, seriesUid!, sopUid!, version);
        var tags = await db.ExtendedQueryTags.AsNoTracking().Where(t => t.Status != ExtendedQueryTagStatus.Deleting).ToListAsync(ct);

        long contentLength;
        Stream? rewritten = null;
        try
        {
            Stream upload;
            if (HasPart10Header(stream))
            {
                // Preamble sanitisation: the 128-byte preamble is replaced by zeros (as Azure does).
                stream.Position = 0;
                await stream.WriteAsync(new byte[128], ct);
                stream.Position = 0;
                upload = stream;
            }
            else
            {
                rewritten = tempFiles.Create();
                await new DicomFile(ds).SaveAsync(rewritten);
                rewritten.Position = 0;
                upload = rewritten;
            }

            contentLength = upload.Length;
            await blobs.PutAsync(key, upload, ct);
        }
        finally
        {
            if (rewritten is not null)
            {
                await rewritten.DisposeAsync();
            }
        }

        try
        {
            var (warnings, replaced) = await IndexAsync(partition, indexed, ds, metadataJson, version, transferSyntax.UID.UID, contentLength, upsert, tags, ct);
            if (replaced is not null)
            {
                await DeleteBlobsQuietlyAsync(partition.Name, indexed, replaced.Value.Version, replaced.Value.Original, ct);
            }

            warnings.InsertRange(0, indexed.Warnings);
            return new StoreInstanceResult(sopClassUid, sopUid, studyUid, seriesUid, null, warnings, []);
        }
        catch (DuplicateInstanceException)
        {
            await DeleteQuietlyAsync(key, ct);
            return Failure(sopClassUid, sopUid, studyUid, seriesUid, StoreFailureCodes.SopInstanceAlreadyExists, "DICOM100: The DICOM instance already exists.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to index instance {SopInstanceUid}", sopUid);
            await DeleteQuietlyAsync(key, ct);
            return Failure(sopClassUid, sopUid, studyUid, seriesUid, StoreFailureCodes.ProcessingFailure, "The instance could not be indexed.");
        }
    }

    private async Task<(List<string> Warnings, (long Version, long? Original)? Replaced)> IndexAsync(
        PartitionEntity partition,
        IndexedInstance indexed,
        DicomDataset ds,
        string metadataJson,
        long version,
        string transferSyntaxUid,
        long contentLength,
        bool upsert,
        List<ExtendedQueryTagEntity> tags,
        CancellationToken ct)
    {
        using var _ = await gate.AcquireAsync(ct);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var now = DateTime.UtcNow;
                var study = await IndexWriter.UpsertStudyAsync(db, partition.Key, indexed, now, ct);
                var series = await IndexWriter.UpsertSeriesAsync(db, study, indexed, now, ct);

                var instance = await db.Instances.FirstOrDefaultAsync(
                    i => i.PartitionKey == partition.Key && i.StudyInstanceUid == indexed.StudyInstanceUid
                        && i.SeriesInstanceUid == indexed.SeriesInstanceUid && i.SopInstanceUid == indexed.SopInstanceUid, ct);
                (long, long?)? replaced = null;
                if (instance is not null)
                {
                    if (!upsert)
                    {
                        throw new DuplicateInstanceException();
                    }

                    replaced = (instance.Version, instance.OriginalVersion);
                    instance.OriginalVersion = null;
                }
                else
                {
                    instance = new InstanceEntity
                    {
                        PartitionKey = partition.Key,
                        StudyKey = study.Key,
                        SeriesKey = series.Key,
                        StudyInstanceUid = indexed.StudyInstanceUid,
                        SeriesInstanceUid = indexed.SeriesInstanceUid,
                        SopInstanceUid = indexed.SopInstanceUid,
                        SopClassUid = indexed.SopClassUid,
                        TransferSyntaxUid = transferSyntaxUid,
                        MetadataJson = metadataJson,
                        CreatedDate = now,
                    };
                    db.Instances.Add(instance);
                }

                IndexWriter.ApplyInstance(instance, indexed, metadataJson, version, transferSyntaxUid, contentLength, now);
                await db.SaveChangesAsync(ct);

                var warnings = await IndexWriter.WriteExtendedQueryTagValuesAsync(db, tags, ds, instance, ct);

                db.ChangeFeed.Add(new ChangeFeedEntity
                {
                    Timestamp = now,
                    Action = Data.Entities.ChangeFeedAction.Create,
                    PartitionKey = partition.Key,
                    PartitionName = partition.Name,
                    StudyInstanceUid = indexed.StudyInstanceUid,
                    SeriesInstanceUid = indexed.SeriesInstanceUid,
                    SopInstanceUid = indexed.SopInstanceUid,
                    Version = version,
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                db.ChangeTracker.Clear();
                return (warnings, replaced);
            }
            catch (DbUpdateException) when (attempt < 3)
            {
                db.ChangeTracker.Clear();
                await Task.Delay(TimeSpan.FromMilliseconds(25 * attempt), ct);
            }
            catch (DbUpdateException) when (!upsert)
            {
                db.ChangeTracker.Clear();
                throw new DuplicateInstanceException();
            }
        }
    }

    internal async Task DeleteBlobsQuietlyAsync(string partitionName, IndexedInstance x, long version, long? original, CancellationToken ct)
    {
        await DeleteQuietlyAsync(BlobKeys.Instance(partitionName, x.StudyInstanceUid, x.SeriesInstanceUid, x.SopInstanceUid, version), ct);
        if (original is not null && original != version)
        {
            await DeleteQuietlyAsync(BlobKeys.Instance(partitionName, x.StudyInstanceUid, x.SeriesInstanceUid, x.SopInstanceUid, original.Value), ct);
        }
    }

    private async Task DeleteQuietlyAsync(string key, CancellationToken ct)
    {
        try
        {
            await blobs.DeleteAsync(key, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to delete blob {Key}", key);
        }
    }

    private static bool HasPart10Header(Stream stream)
    {
        if (stream.Length < 132)
        {
            return false;
        }

        stream.Position = 128;
        Span<byte> magic = stackalloc byte[4];
        stream.ReadExactly(magic);
        return magic.SequenceEqual("DICM"u8);
    }

    private static void ValidateRequiredUid(DicomTag tag, string? value, List<string> errors)
    {
        if (value is null)
        {
            errors.Add($"DICOM100: {tag} - The required tag is missing or empty.");
        }
        else if (!DicomIdentifierValidator.IsValidUid(value))
        {
            errors.Add($"DICOM100: {tag} - Content \"{value}\" does not validate VR UI: value is not a valid UID.");
        }
    }

    private static StoreInstanceResult Failure(string? sopClass, string? sop, string? study, string? series, ushort code, string error) =>
        new(sopClass, sop, study, series, code, [], [error]);

    private sealed class DuplicateInstanceException : Exception;
}
