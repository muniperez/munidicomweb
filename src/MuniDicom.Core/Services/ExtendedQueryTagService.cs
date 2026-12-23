using System.Globalization;
using System.Text.Json;
using FellowOakDicom;
using Microsoft.EntityFrameworkCore;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Indexing;
using MuniDicom.Core.Query;

namespace MuniDicom.Core.Services;

public sealed class AddExtendedQueryTagRequest
{
    public string? Path { get; set; }
    public string? VR { get; set; }
    public string? PrivateCreator { get; set; }
    public string? Level { get; set; }
}

public sealed record ReindexInput(List<int> TagKeys);

/// <summary>Management of extended query tags (Azure non-standard API).</summary>
public sealed class ExtendedQueryTagService(MuniDicomDbContext db, OperationService operations, DatabaseWriteGate gate)
{
    public const int MaxTags = 128;

    public async Task<OperationEntity> AddAsync(IReadOnlyList<AddExtendedQueryTagRequest> requests, CancellationToken ct)
    {
        if (requests.Count == 0)
        {
            throw DicomServiceException.BadRequest("At least one extended query tag must be specified.");
        }

        var entities = new List<ExtendedQueryTagEntity>();
        foreach (var request in requests)
        {
            var entity = Validate(request);
            if (entities.Any(e => e.Path == entity.Path))
            {
                throw DicomServiceException.BadRequest($"The extended query tag '{entity.Path}' is specified more than once.");
            }

            entities.Add(entity);
        }

        OperationEntity? operation;
        using (await gate.AcquireAsync(ct))
        {
            var paths = entities.Select(e => e.Path).ToList();
            if (await db.ExtendedQueryTags.AnyAsync(t => paths.Contains(t.Path), ct))
            {
                throw DicomServiceException.Conflict("One or more extended query tags already exist.");
            }

            if (await db.ExtendedQueryTags.CountAsync(ct) + entities.Count > MaxTags)
            {
                throw DicomServiceException.BadRequest($"A maximum of {MaxTags} extended query tags is supported.");
            }

            db.ExtendedQueryTags.AddRange(entities);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }

        operation = await operations.CreateAsync(OperationTypes.Reindex, new ReindexInput(entities.Select(e => e.Key).ToList()), ct);
        using (await gate.AcquireAsync(ct))
        {
            var keys = entities.Select(e => e.Key).ToList();
            await db.ExtendedQueryTags.Where(t => keys.Contains(t.Key)).ExecuteUpdateAsync(u => u.SetProperty(t => t.OperationId, operation.Id), ct);
        }

        return operation;
    }

    public Task<List<ExtendedQueryTagEntity>> ListAsync(int limit, int offset, CancellationToken ct) =>
        db.ExtendedQueryTags.AsNoTracking().OrderBy(t => t.Key).Skip(offset).Take(limit).ToListAsync(ct);

    public async Task<ExtendedQueryTagEntity> GetAsync(string tagPath, CancellationToken ct)
    {
        var path = NormalizePath(tagPath);
        return await db.ExtendedQueryTags.AsNoTracking().FirstOrDefaultAsync(t => t.Path == path, ct)
            ?? throw DicomServiceException.NotFound($"The extended query tag '{tagPath}' is not found.");
    }

    public async Task DeleteAsync(string tagPath, CancellationToken ct)
    {
        var tag = await GetAsync(tagPath, ct);
        using (await gate.AcquireAsync(ct))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.ExtendedQueryTagValues.Where(v => v.TagKey == tag.Key).ExecuteDeleteAsync(ct);
            await db.ExtendedQueryTagErrors.Where(v => v.TagKey == tag.Key).ExecuteDeleteAsync(ct);
            await db.ExtendedQueryTags.Where(t => t.Key == tag.Key).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
        }
    }

    public async Task<ExtendedQueryTagEntity> UpdateQueryStatusAsync(string tagPath, string body, CancellationToken ct)
    {
        var tag = await GetAsync(tagPath, ct);
        QueryStatus status;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var property = doc.RootElement.EnumerateObject().FirstOrDefault(p => p.Name.Equals("queryStatus", StringComparison.OrdinalIgnoreCase));
            status = property.Value.ValueKind switch
            {
                JsonValueKind.String when Enum.TryParse<QueryStatus>(property.Value.GetString(), true, out var s) => s,
                JsonValueKind.Number when property.Value.TryGetInt32(out var n) && Enum.IsDefined((QueryStatus)n) => (QueryStatus)n,
                _ => throw DicomServiceException.BadRequest("The 'queryStatus' value must be 'Enabled' or 'Disabled'."),
            };
        }
        catch (JsonException)
        {
            throw DicomServiceException.BadRequest("The request body is not valid JSON.");
        }

        using (await gate.AcquireAsync(ct))
        {
            await db.ExtendedQueryTags.Where(t => t.Key == tag.Key).ExecuteUpdateAsync(u => u.SetProperty(t => t.QueryStatus, status), ct);
        }

        tag.QueryStatus = status;
        return tag;
    }

    public async Task<List<ExtendedQueryTagErrorEntity>> GetErrorsAsync(string tagPath, int limit, int offset, CancellationToken ct)
    {
        var tag = await GetAsync(tagPath, ct);
        return await db.ExtendedQueryTagErrors.AsNoTracking().Where(e => e.TagKey == tag.Key).OrderBy(e => e.Key).Skip(offset).Take(limit).ToListAsync(ct);
    }

    public static string NormalizePath(string tagPath)
    {
        var tag = QidoQuery.ParseAttributeId(tagPath) ?? throw DicomServiceException.BadRequest($"The tag path '{tagPath}' is invalid.");
        return Format(tag);
    }

    private static string Format(DicomTag tag) => string.Create(CultureInfo.InvariantCulture, $"{tag.Group:X4}{tag.Element:X4}");

    private static ExtendedQueryTagEntity Validate(AddExtendedQueryTagRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Path))
        {
            throw DicomServiceException.BadRequest("The extended query tag path is required.");
        }

        var tag = QidoQuery.ParseAttributeId(request.Path) ?? throw DicomServiceException.BadRequest($"The tag path '{request.Path}' is invalid.");
        if (tag.Group is 0x0000 or 0x0002 or 0x0006 or 0xFFFE || tag == DicomTag.PixelData)
        {
            throw DicomServiceException.BadRequest($"The tag '{request.Path}' cannot be used as an extended query tag.");
        }

        if (QidoQuery.CoreAttributes.Any(a => a.Tag == tag))
        {
            throw DicomServiceException.BadRequest($"The tag '{request.Path}' is already supported for searching.");
        }

        if (!Enum.TryParse<QueryTagLevel>(request.Level, true, out var level) || !Enum.IsDefined(level))
        {
            throw DicomServiceException.BadRequest("The extended query tag level must be 'Study', 'Series' or 'Instance'.");
        }

        string vr;
        if (tag.IsPrivate)
        {
            if (tag.Element <= 0x00FF)
            {
                throw DicomServiceException.BadRequest("Private creator elements cannot be extended query tags.");
            }

            if (string.IsNullOrWhiteSpace(request.VR))
            {
                throw DicomServiceException.BadRequest("The VR is required for private tags.");
            }

            if (string.IsNullOrWhiteSpace(request.PrivateCreator))
            {
                throw DicomServiceException.BadRequest("The privateCreator is required for private tags.");
            }

            vr = request.VR.Trim().ToUpperInvariant();
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(request.PrivateCreator))
            {
                throw DicomServiceException.BadRequest("The privateCreator must not be specified for standard tags.");
            }

            var entry = DicomDictionary.Default[tag];
            if (entry is null || entry == DicomDictionary.UnknownTag)
            {
                throw DicomServiceException.BadRequest($"The tag '{request.Path}' is not a known standard tag.");
            }

            var dictionaryVrs = entry.ValueRepresentations.Select(v => v.Code).ToList();
            vr = string.IsNullOrWhiteSpace(request.VR) ? dictionaryVrs[0] : request.VR.Trim().ToUpperInvariant();
            if (!dictionaryVrs.Contains(vr))
            {
                throw DicomServiceException.BadRequest($"The VR '{vr}' does not match the dictionary VR of tag '{request.Path}'.");
            }
        }

        if (!ExtendedQueryTagValueExtractor.SupportedVrs.Contains(vr))
        {
            throw DicomServiceException.BadRequest($"The VR '{vr}' is not supported for extended query tags.");
        }

        return new ExtendedQueryTagEntity
        {
            Path = Format(tag),
            VR = vr,
            PrivateCreator = tag.IsPrivate ? request.PrivateCreator!.Trim() : null,
            Level = level,
            Status = ExtendedQueryTagStatus.Adding,
            QueryStatus = QueryStatus.Enabled,
            CreatedTime = DateTime.UtcNow,
        };
    }
}

/// <summary>Re-indexes existing instances for newly added extended query tags (uses stored metadata, not blobs).</summary>
public sealed class ReindexOperationHandler(MuniDicomDbContext db, DatabaseWriteGate gate) : IOperationHandler
{
    private const int BatchSize = 200;

    public string Type => OperationTypes.Reindex;

    public async Task<OperationOutcome> ExecuteAsync(OperationEntity operation, Func<int, Task> reportProgress, CancellationToken ct)
    {
        var input = JsonSerializer.Deserialize<ReindexInput>(operation.InputJson!, OperationService.JsonOptions)!;
        var tags = await db.ExtendedQueryTags.AsNoTracking().Where(t => input.TagKeys.Contains(t.Key)).ToListAsync(ct);
        if (tags.Count == 0)
        {
            return new OperationOutcome(true, null);
        }

        var total = await db.Instances.CountAsync(ct);
        var processed = 0;
        long lastKey = 0;
        var errorCounts = tags.ToDictionary(t => t.Key, _ => 0);
        while (true)
        {
            var batch = await db.Instances.AsNoTracking().Where(i => i.Key > lastKey).OrderBy(i => i.Key).Take(BatchSize).ToListAsync(ct);
            if (batch.Count == 0)
            {
                break;
            }

            using (await gate.AcquireAsync(ct))
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                foreach (var instance in batch)
                {
                    var dataset = DicomJson.Deserialize(instance.MetadataJson);
                    foreach (var tag in tags)
                    {
                        ExtendedQueryTagValueExtractor.Extract(dataset, tag, out var error);
                        if (error is not null)
                        {
                            errorCounts[tag.Key]++;
                            db.ExtendedQueryTagErrors.Add(new ExtendedQueryTagErrorEntity
                            {
                                TagKey = tag.Key,
                                PartitionKey = instance.PartitionKey,
                                StudyInstanceUid = instance.StudyInstanceUid,
                                SeriesInstanceUid = instance.SeriesInstanceUid,
                                SopInstanceUid = instance.SopInstanceUid,
                                CreatedTime = DateTime.UtcNow,
                                ErrorMessage = error,
                            });
                        }
                    }

                    await IndexWriter.WriteExtendedQueryTagValuesAsync(db, tags, dataset, instance, ct);
                }

                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                db.ChangeTracker.Clear();
            }

            lastKey = batch[^1].Key;
            processed += batch.Count;
            await reportProgress(total == 0 ? 99 : processed * 100 / total);
        }

        using (await gate.AcquireAsync(ct))
        {
            foreach (var tag in tags)
            {
                var errors = errorCounts[tag.Key];
                await db.ExtendedQueryTags.Where(t => t.Key == tag.Key).ExecuteUpdateAsync(
                    u => u.SetProperty(t => t.Status, ExtendedQueryTagStatus.Ready).SetProperty(t => t.ErrorCount, errors).SetProperty(t => t.OperationId, (Guid?)null), ct);
            }
        }

        return new OperationOutcome(true, null, tags.Select(t => $"extendedquerytags/{t.Path}").ToList());
    }
}
