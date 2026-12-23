using System.Text.Json;
using System.Text.Json.Nodes;
using FellowOakDicom;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MuniDicom.Core.Configuration;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Indexing;
using MuniDicom.Core.Storage;

namespace MuniDicom.Core.Services;

public sealed record UpdateInput(string PartitionName, List<string> StudyInstanceUids, string ChangeDatasetJson);

public sealed class UpdateResults
{
    public int StudyProcessed { get; set; }
    public int StudyUpdated { get; set; }
    public int StudyFailed { get; set; }
    public long InstanceUpdated { get; set; }
    public List<string> Errors { get; set; } = [];
}

/// <summary>Azure "bulk update" API: rewrites patient/study/series/instance attributes of stored studies.</summary>
public sealed class UpdateService(
    MuniDicomDbContext db,
    PartitionService partitions,
    OperationService operations,
    IOptions<MuniDicomOptions> options)
{
    private static readonly HashSet<uint> UpdatableTags =
    [
        // Patient identification module
        0x00100010, 0x00100020, 0x00101000, 0x00100022, 0x00101001, 0x00101005, 0x00101060, 0x00101090, 0x00100021,
        // Patient demographic module
        0x00101010, 0x00102180, 0x00403001, 0x00100030, 0x00100032, 0x00100040, 0x00100200, 0x00101020, 0x00101030,
        0x00101040, 0x00101080, 0x00101081, 0x00102150, 0x00102152, 0x00102154, 0x00102160, 0x001021F0, 0x00104000,
        0x00102297, 0x00102298, 0x00102299, 0x00102201, 0x00102292, 0x00102295,
        // Study
        0x00080090, 0x00080050, 0x00081030, 0x00080020, 0x00080030, 0x00200010, 0x00081080, 0x00401001,
        // Series
        0x0008103E, 0x00200052, 0x00200011, 0x00080021, 0x00080031, 0x00180015, 0x00200060,
        // Instance
        0x00200013, 0x00080022, 0x00080032, 0x00200062, 0x00240113,
    ];

    private static readonly HashSet<uint> UidTags = [0x0020000D, 0x0020000E, 0x00080018];

    public async Task<OperationEntity> StartAsync(string partitionName, string requestBody, CancellationToken ct)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(requestBody);
        }
        catch (JsonException)
        {
            throw DicomServiceException.BadRequest("The request body is not valid JSON.");
        }

        if (root is not JsonObject obj)
        {
            throw DicomServiceException.BadRequest("The request body must be a JSON object.");
        }

        var uidsNode = Find(obj, "studyInstanceUids") as JsonArray;
        var changeNode = Find(obj, "changeDataset") as JsonObject;
        if (uidsNode is null || uidsNode.Count == 0 || changeNode is null || changeNode.Count == 0)
        {
            throw DicomServiceException.BadRequest("Both 'studyInstanceUids' and 'changeDataset' are required.");
        }

        if (Find(obj, "seriesInstanceUid") is not null || Find(obj, "sopInstanceUid") is not null)
        {
            throw DicomServiceException.BadRequest("Series and SOP instance scoped updates (UID changes) are not supported by munidicom.");
        }

        var max = options.Value.Dicom.MaxStudiesPerUpdate;
        if (uidsNode.Count > max)
        {
            throw DicomServiceException.BadRequest($"A maximum of {max} studies can be updated in a single operation.");
        }

        var uids = new List<string>();
        foreach (var node in uidsNode)
        {
            var uid = node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;
            uids.Add(DicomIdentifierValidator.ValidateUid(uid, "StudyInstanceUID"));
        }

        if (uids.Distinct(StringComparer.Ordinal).Count() != uids.Count)
        {
            throw DicomServiceException.BadRequest("The studyInstanceUids contain duplicates.");
        }

        var changeJson = changeNode.ToJsonString();
        DicomDataset change;
        try
        {
            change = DicomJson.Deserialize(changeJson);
        }
        catch (Exception)
        {
            throw DicomServiceException.BadRequest("The changeDataset is not a valid DICOM JSON dataset.");
        }

        ValidateChangeDataset(change);
        await partitions.GetRequiredAsync(partitionName, ct);

        var running = await db.Operations.AsNoTracking()
            .Where(o => o.Type == OperationTypes.Update && (o.Status == OperationStatuses.NotStarted || o.Status == OperationStatuses.Running))
            .Select(o => o.InputJson).ToListAsync(ct);
        foreach (var input in running)
        {
            var other = input is null ? null : JsonSerializer.Deserialize<UpdateInput>(input, OperationService.JsonOptions);
            if (other is not null && other.PartitionName == partitionName && other.StudyInstanceUids.Intersect(uids).Any())
            {
                throw DicomServiceException.Conflict("Another update operation is already running for one of the requested studies.");
            }
        }

        return await operations.CreateAsync(OperationTypes.Update, new UpdateInput(partitionName, uids, DicomJson.Serialize(change)), ct);
    }

    internal static void ValidateChangeDataset(DicomDataset change)
    {
        foreach (var item in change)
        {
            var key = ((uint)item.Tag.Group << 16) | item.Tag.Element;
            if (UidTags.Contains(key))
            {
                throw DicomServiceException.BadRequest($"Updating {item.Tag} is not supported by munidicom.");
            }

            if (!UpdatableTags.Contains(key))
            {
                throw DicomServiceException.BadRequest($"The attribute {item.Tag} cannot be updated.");
            }

            if (item is DicomSequence)
            {
                throw DicomServiceException.BadRequest($"Sequence attribute {item.Tag} cannot be updated.");
            }

            if (item is DicomElement { Count: 0 })
            {
                throw DicomServiceException.BadRequest($"The attribute {item.Tag} cannot be updated to an empty value.");
            }
        }
    }

    private static JsonNode? Find(JsonObject obj, string name) =>
        obj.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}

/// <summary>Background execution of bulk update operations.</summary>
public sealed class UpdateOperationHandler(
    MuniDicomDbContext db,
    IBlobStore blobs,
    RetrieveService retrieve,
    DatabaseWriteGate gate,
    TempFiles tempFiles,
    ILogger<UpdateOperationHandler> logger) : IOperationHandler
{
    public string Type => OperationTypes.Update;

    public async Task<OperationOutcome> ExecuteAsync(OperationEntity operation, Func<int, Task> reportProgress, CancellationToken ct)
    {
        var input = JsonSerializer.Deserialize<UpdateInput>(operation.InputJson!, OperationService.JsonOptions)!;
        var change = DicomJson.Deserialize(input.ChangeDatasetJson);
        var tags = await db.ExtendedQueryTags.AsNoTracking().Where(t => t.Status != ExtendedQueryTagStatus.Deleting).ToListAsync(ct);
        var results = new UpdateResults();

        for (var s = 0; s < input.StudyInstanceUids.Count; s++)
        {
            var studyUid = input.StudyInstanceUids[s];
            results.StudyProcessed++;
            List<InstanceLocation> instances;
            try
            {
                instances = await retrieve.GetInstancesAsync(input.PartitionName, studyUid, null, null, ct);
            }
            catch (DicomServiceException)
            {
                results.StudyFailed++;
                results.Errors.Add($"Study {studyUid} was not found.");
                continue;
            }

            var failed = false;
            foreach (var instance in instances)
            {
                try
                {
                    await UpdateInstanceAsync(instance, change, tags, ct);
                    results.InstanceUpdated++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Failed to update instance {SopInstanceUid}", instance.SopInstanceUid);
                    failed = true;
                    results.Errors.Add($"Failed to update instance {instance.SopInstanceUid} of study {studyUid}.");
                }
            }

            if (failed)
            {
                results.StudyFailed++;
            }
            else
            {
                results.StudyUpdated++;
            }

            await reportProgress((s + 1) * 100 / input.StudyInstanceUids.Count);
        }

        return new OperationOutcome(results.StudyFailed == 0, results);
    }

    private async Task UpdateInstanceAsync(InstanceLocation location, DicomDataset change, List<ExtendedQueryTagEntity> tags, CancellationToken ct)
    {
        var (file, source) = await retrieve.OpenDicomAsync(location, original: false, ct);
        var newVersion = VersionGenerator.Next();
        var newKey = BlobKeys.Instance(location.PartitionName, location.StudyInstanceUid, location.SeriesInstanceUid, location.SopInstanceUid, newVersion);
        IndexedInstance indexed;
        string metadataJson;
        long length;
        await using (source)
        {
            foreach (var item in change)
            {
                file.Dataset.AddOrUpdate(item);
            }

            file.FileMetaInfo.ImplementationVersionName = "MUNIDICOM";
            indexed = IndexedInstance.Extract(file.Dataset, location.StudyInstanceUid, location.SeriesInstanceUid, location.SopInstanceUid,
                DicomText.GetString(file.Dataset, DicomTag.SOPClassUID) ?? string.Empty);
            metadataJson = MetadataBuilder.BuildJson(file.Dataset);

            await using var output = tempFiles.Create();
            await file.SaveAsync(output);
            output.Position = 0;
            length = output.Length;
            await blobs.PutAsync(newKey, output, ct);
        }

        long? obsolete = null;
        try
        {
            using (await gate.AcquireAsync(ct))
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var instance = await db.Instances.FirstAsync(i => i.Key == location.Key, ct);
                var now = DateTime.UtcNow;
                var previous = instance.Version;
                instance.OriginalVersion ??= previous;
                if (instance.OriginalVersion != previous)
                {
                    obsolete = previous;
                }

                var study = await IndexWriter.UpsertStudyAsync(db, instance.PartitionKey, indexed, now, ct);
                await IndexWriter.UpsertSeriesAsync(db, study, indexed, now, ct);
                IndexWriter.ApplyInstance(instance, indexed, metadataJson, newVersion, instance.TransferSyntaxUid, length, now);
                await db.SaveChangesAsync(ct);
                await IndexWriter.WriteExtendedQueryTagValuesAsync(db, tags, file.Dataset, instance, ct);
                db.ChangeFeed.Add(new ChangeFeedEntity
                {
                    Timestamp = now,
                    Action = Data.Entities.ChangeFeedAction.Update,
                    PartitionKey = instance.PartitionKey,
                    PartitionName = location.PartitionName,
                    StudyInstanceUid = instance.StudyInstanceUid,
                    SeriesInstanceUid = instance.SeriesInstanceUid,
                    SopInstanceUid = instance.SopInstanceUid,
                    Version = newVersion,
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                db.ChangeTracker.Clear();
            }
        }
        catch
        {
            db.ChangeTracker.Clear();
            await blobs.DeleteAsync(newKey, ct);
            throw;
        }

        if (obsolete is { } version)
        {
            await blobs.DeleteAsync(BlobKeys.Instance(location.PartitionName, location.StudyInstanceUid, location.SeriesInstanceUid, location.SopInstanceUid, version), ct);
        }
    }
}
