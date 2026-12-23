using System.Globalization;
using System.Linq.Expressions;
using FellowOakDicom;
using Microsoft.EntityFrameworkCore;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Query;

namespace MuniDicom.Core.Services;

public static class ProcedureStepStates
{
    public const string Scheduled = "SCHEDULED";
    public const string InProgress = "IN PROGRESS";
    public const string Canceled = "CANCELED";
    public const string Completed = "COMPLETED";
}

/// <summary>Result of a UPS state transition; <see cref="Warning"/> is surfaced as an HTTP Warning header.</summary>
public sealed record WorkitemTransition(string? Warning);

/// <summary>UPS-RS (worklist) push/pull: create, retrieve, update, change state, request cancellation and search.</summary>
public sealed class WorkitemService(MuniDicomDbContext db, PartitionService partitions, DatabaseWriteGate gate)
{
    public const string UpsPushSopClassUid = "1.2.840.10008.5.1.4.34.6.1";
    private const int DefaultLimit = 100;
    private const int MaxLimit = 4000;

    public async Task<WorkitemEntity> CreateAsync(string partitionName, string? workitemUid, string body, CancellationToken ct)
    {
        var dataset = ParseSingle(body);
        var datasetUid = DicomText.GetString(dataset, DicomTag.SOPInstanceUID);
        var uid = workitemUid ?? datasetUid;
        DicomIdentifierValidator.ValidateUid(uid, "Workitem UID");
        if (workitemUid is not null && datasetUid is not null && datasetUid != workitemUid)
        {
            throw DicomServiceException.BadRequest("The SOPInstanceUID in the dataset does not match the workitem UID in the request.");
        }

        var state = DicomText.GetString(dataset, DicomTag.ProcedureStepState);
        if (state is not null && !string.Equals(state, ProcedureStepStates.Scheduled, StringComparison.OrdinalIgnoreCase))
        {
            throw DicomServiceException.BadRequest("The Procedure Step State of a new workitem must be SCHEDULED.");
        }

        if (DicomText.GetString(dataset, DicomTag.TransactionUID) is not null)
        {
            throw DicomServiceException.BadRequest("The Transaction UID must not be present when creating a workitem.");
        }

        dataset.AddOrUpdate(DicomTag.SOPInstanceUID, uid!);
        dataset.AddOrUpdate(DicomTag.ProcedureStepState, ProcedureStepStates.Scheduled);
        if (!dataset.Contains(DicomTag.SOPClassUID))
        {
            dataset.AddOrUpdate(DicomTag.SOPClassUID, UpsPushSopClassUid);
        }

        dataset.Remove(DicomTag.TransactionUID);
        var partition = await partitions.GetOrCreateAsync(partitionName, ct);
        using (await gate.AcquireAsync(ct))
        {
            if (await db.Workitems.AnyAsync(w => w.PartitionKey == partition.Key && w.WorkitemUid == uid, ct))
            {
                throw DicomServiceException.Conflict($"The workitem '{uid}' already exists.");
            }

            var now = DateTime.UtcNow;
            var entity = new WorkitemEntity
            {
                PartitionKey = partition.Key,
                WorkitemUid = uid!,
                ProcedureStepState = ProcedureStepStates.Scheduled,
                DatasetJson = string.Empty,
                CreatedDate = now,
            };
            Apply(entity, dataset, now);
            db.Workitems.Add(entity);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                throw DicomServiceException.Conflict($"The workitem '{uid}' already exists.");
            }

            db.ChangeTracker.Clear();
            return entity;
        }
    }

    public async Task<DicomDataset> RetrieveAsync(string partitionName, string workitemUid, CancellationToken ct)
    {
        var entity = await GetAsync(partitionName, workitemUid, tracked: false, ct);
        return ForResponse(entity.DatasetJson);
    }

    public async Task UpdateAsync(string partitionName, string workitemUid, string? transactionUid, string body, CancellationToken ct)
    {
        var changes = ParseSingle(body);
        if (changes.Contains(DicomTag.ProcedureStepState))
        {
            throw DicomServiceException.BadRequest("The Procedure Step State cannot be changed with an update; use the change state transaction.");
        }

        if (changes.Contains(DicomTag.TransactionUID))
        {
            throw DicomServiceException.BadRequest("The Transaction UID cannot be set with an update.");
        }

        var newUid = DicomText.GetString(changes, DicomTag.SOPInstanceUID);
        if (newUid is not null && newUid != workitemUid)
        {
            throw DicomServiceException.BadRequest("The SOPInstanceUID of a workitem cannot be changed.");
        }

        using (await gate.AcquireAsync(ct))
        {
            var entity = await GetAsync(partitionName, workitemUid, tracked: true, ct);
            switch (entity.ProcedureStepState)
            {
                case ProcedureStepStates.Completed or ProcedureStepStates.Canceled:
                    throw DicomServiceException.BadRequest($"The workitem is in the {entity.ProcedureStepState} state and cannot be updated.");
                case ProcedureStepStates.Scheduled when transactionUid is not null:
                    throw DicomServiceException.BadRequest("The Transaction UID must not be provided for a SCHEDULED workitem.");
                case ProcedureStepStates.InProgress when transactionUid is null:
                    throw DicomServiceException.BadRequest("The Transaction UID is missing.");
                case ProcedureStepStates.InProgress when transactionUid != entity.TransactionUid:
                    throw DicomServiceException.BadRequest("The Transaction UID is incorrect.");
            }

            var dataset = DicomJson.Deserialize(entity.DatasetJson);
            foreach (var item in changes)
            {
                dataset.AddOrUpdate(item);
            }

            Apply(entity, dataset, DateTime.UtcNow);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
    }

    public async Task<WorkitemTransition> ChangeStateAsync(string partitionName, string workitemUid, string body, CancellationToken ct)
    {
        var request = ParseSingle(body);
        var transactionUid = DicomText.GetString(request, DicomTag.TransactionUID);
        var requested = DicomText.GetString(request, DicomTag.ProcedureStepState)?.ToUpperInvariant();
        if (transactionUid is null)
        {
            throw DicomServiceException.BadRequest("The Transaction UID is missing.");
        }

        DicomIdentifierValidator.ValidateUid(transactionUid, "TransactionUID");
        if (requested is not (ProcedureStepStates.InProgress or ProcedureStepStates.Completed or ProcedureStepStates.Canceled))
        {
            throw DicomServiceException.BadRequest("The requested Procedure Step State must be IN PROGRESS, COMPLETED or CANCELED.");
        }

        using (await gate.AcquireAsync(ct))
        {
            var entity = await GetAsync(partitionName, workitemUid, tracked: true, ct);
            var current = entity.ProcedureStepState;
            string? warning = null;
            if (requested == ProcedureStepStates.InProgress)
            {
                if (current != ProcedureStepStates.Scheduled)
                {
                    throw DicomServiceException.BadRequest($"The workitem is in the {current} state and cannot be changed to IN PROGRESS.");
                }

                entity.TransactionUid = transactionUid;
            }
            else
            {
                if (current == requested && entity.TransactionUid == transactionUid)
                {
                    warning = $"299 munidicom \"The UPS is already in the requested state of {requested}.\"";
                }
                else if (current != ProcedureStepStates.InProgress)
                {
                    throw DicomServiceException.BadRequest($"The workitem is in the {current} state and cannot be changed to {requested}.");
                }
                else if (entity.TransactionUid != transactionUid)
                {
                    throw DicomServiceException.BadRequest("The Transaction UID is incorrect.");
                }
            }

            if (warning is null)
            {
                var dataset = DicomJson.Deserialize(entity.DatasetJson);
                dataset.AddOrUpdate(DicomTag.ProcedureStepState, requested);
                if (requested == ProcedureStepStates.Canceled)
                {
                    dataset.AddOrUpdate(DicomTag.ProcedureStepCancellationDateTime, DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
                }

                Apply(entity, dataset, DateTime.UtcNow);
                await db.SaveChangesAsync(ct);
            }

            db.ChangeTracker.Clear();
            return new WorkitemTransition(warning);
        }
    }

    public async Task<WorkitemTransition> RequestCancellationAsync(string partitionName, string workitemUid, string? body, CancellationToken ct)
    {
        var request = string.IsNullOrWhiteSpace(body) ? new DicomDataset() : ParseSingle(body);
        using (await gate.AcquireAsync(ct))
        {
            var entity = await GetAsync(partitionName, workitemUid, tracked: true, ct);
            switch (entity.ProcedureStepState)
            {
                case ProcedureStepStates.Canceled:
                    db.ChangeTracker.Clear();
                    return new WorkitemTransition("299 munidicom \"The UPS is already in the requested state of CANCELED.\"");
                case ProcedureStepStates.InProgress:
                    throw DicomServiceException.Conflict("The workitem is IN PROGRESS; cancellation requests are only accepted for SCHEDULED workitems.");
                case ProcedureStepStates.Completed:
                    throw DicomServiceException.Conflict("The workitem is already COMPLETED.");
            }

            var dataset = DicomJson.Deserialize(entity.DatasetJson);
            dataset.AddOrUpdate(DicomTag.ProcedureStepState, ProcedureStepStates.Canceled);
            dataset.AddOrUpdate(DicomTag.ProcedureStepCancellationDateTime, DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
            foreach (var tag in new[] { DicomTag.ReasonForCancellation, DicomTag.ProcedureStepDiscontinuationReasonCodeSequence, DicomTag.ContactURI, DicomTag.ContactDisplayName })
            {
                if (request.Contains(tag))
                {
                    dataset.AddOrUpdate(request.GetDicomItem<DicomItem>(tag));
                }
            }

            Apply(entity, dataset, DateTime.UtcNow);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            return new WorkitemTransition(null);
        }
    }

    public async Task<List<DicomDataset>> SearchAsync(string partitionName, IEnumerable<KeyValuePair<string, string?>> parameters, CancellationToken ct)
    {
        var partition = await db.Partitions.AsNoTracking().FirstOrDefaultAsync(p => p.Name == partitionName, ct);
        int limit = DefaultLimit, offset = 0;
        var fuzzy = false;
        var filters = new List<(string Path, string Value)>();
        foreach (var (rawKey, rawValue) in parameters)
        {
            var key = rawKey.Trim();
            var value = rawValue ?? string.Empty;
            switch (key.ToLowerInvariant())
            {
                case "limit":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) || limit < 1 || limit > MaxLimit)
                    {
                        throw DicomServiceException.BadRequest($"The limit must be between 1 and {MaxLimit}.");
                    }

                    continue;
                case "offset":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out offset) || offset < 0)
                    {
                        throw DicomServiceException.BadRequest("The offset must be a non-negative integer.");
                    }

                    continue;
                case "fuzzymatching":
                    if (!bool.TryParse(value, out fuzzy))
                    {
                        throw DicomServiceException.BadRequest("The fuzzymatching parameter must be 'true' or 'false'.");
                    }

                    continue;
                case "includefield":
                    continue;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                throw DicomServiceException.BadRequest($"The query parameter '{key}' cannot have an empty value.");
            }

            filters.Add((NormalizePath(key), value));
        }

        if (partition is null)
        {
            return [];
        }

        var query = db.Workitems.AsNoTracking().Where(w => w.PartitionKey == partition.Key);
        foreach (var (path, value) in filters)
        {
            query = query.Where(Filter(path, value, fuzzy));
        }

        var page = await query.OrderByDescending(w => w.Key).Skip(offset).Take(limit).Select(w => w.DatasetJson).ToListAsync(ct);
        return page.Select(ForResponse).ToList();
    }

    private static Expression<Func<WorkitemEntity, bool>> Filter(string path, string value, bool fuzzy)
    {
        string Text() => DicomText.Normalize(value) ?? string.Empty;
        Expression<Func<WorkitemEntity, bool>> TextMatch(Expression<Func<WorkitemEntity, string?>> column)
        {
            var normalized = Text();
            return DicomText.HasWildcard(normalized) ? Predicates.Like(column, DicomText.WildcardToLike(normalized)) : Predicates.Equal(column, normalized);
        }

        switch (path)
        {
            case "00100010":
                if (fuzzy)
                {
                    var tokens = DicomText.FuzzyTokens(value);
                    Expression<Func<WorkitemEntity, bool>> result = w => true;
                    foreach (var token in tokens)
                    {
                        var like = "% " + DicomText.EscapeLike(token) + "%";
                        var predicate = Predicates.Like<WorkitemEntity>(w => w.PatientNameWords, like);
                        var param = result.Parameters[0];
                        var body = new ParameterSwap(predicate.Parameters[0], param).Visit(predicate.Body);
                        result = Expression.Lambda<Func<WorkitemEntity, bool>>(Expression.AndAlso(result.Body, body), param);
                    }

                    return result;
                }

                var name = DicomText.NormalizePersonName(value) ?? string.Empty;
                return DicomText.HasWildcard(name) ? Predicates.Like<WorkitemEntity>(w => w.PatientName, DicomText.WildcardToLike(name)) : Predicates.Equal<WorkitemEntity>(w => w.PatientName, name);
            case "00100020":
                return TextMatch(w => w.PatientId);
            case "0040A370.00080050":
                return TextMatch(w => w.AccessionNumber);
            case "0040A370.00401001":
                return TextMatch(w => w.RequestedProcedureId);
            case "00404025.00080100":
                return TextMatch(w => w.ScheduledStationNameCode);
            case "00404026.00080100":
                return TextMatch(w => w.ScheduledStationClassCode);
            case "00404027.00080100":
                return TextMatch(w => w.ScheduledStationGeographicLocationCode);
            case "00741000":
                return TextMatch(w => w.ProcedureStepState);
            case "0020000D":
                return Predicates.In<WorkitemEntity>(w => w.StudyInstanceUid, QidoQuery.SplitList(value));
            case "00404005":
                var dash = value.IndexOf('-', StringComparison.Ordinal);
                if (dash < 0)
                {
                    return Predicates.Like<WorkitemEntity>(w => w.ScheduledProcedureStepStartDateTime, DicomText.EscapeLike(value.Trim()) + "%");
                }

                var from = value[..dash].Trim();
                var to = value[(dash + 1)..].Trim();
                if (from.Length == 0 && to.Length == 0)
                {
                    throw DicomServiceException.BadRequest($"The range '{value}' is invalid.");
                }

                return Predicates.Range<WorkitemEntity>(w => w.ScheduledProcedureStepStartDateTime, from.Length == 0 ? null : from, to.Length == 0 ? null : to + "~");
            default:
                throw DicomServiceException.BadRequest($"The attribute '{path}' is not supported for searching workitems.");
        }
    }

    private static string NormalizePath(string key)
    {
        var parts = key.Split('.');
        var formatted = new List<string>();
        foreach (var part in parts)
        {
            var tag = QidoQuery.ParseAttributeId(part) ?? throw DicomServiceException.BadRequest($"The query parameter '{key}' is invalid.");
            formatted.Add(string.Create(CultureInfo.InvariantCulture, $"{tag.Group:X4}{tag.Element:X4}"));
        }

        return string.Join('.', formatted);
    }

    private async Task<WorkitemEntity> GetAsync(string partitionName, string workitemUid, bool tracked, CancellationToken ct)
    {
        DicomIdentifierValidator.ValidateUid(workitemUid, "Workitem UID");
        var partition = await partitions.FindAsync(partitionName, ct) ?? throw DicomServiceException.NotFound("The specified workitem cannot be found.");
        var query = tracked ? db.Workitems : db.Workitems.AsNoTracking();
        return await query.FirstOrDefaultAsync(w => w.PartitionKey == partition.Key && w.WorkitemUid == workitemUid, ct)
            ?? throw DicomServiceException.NotFound("The specified workitem cannot be found.");
    }

    private static DicomDataset ParseSingle(string body)
    {
        List<DicomDataset> datasets;
        try
        {
            datasets = DicomJson.DeserializeOneOrMany(body);
        }
        catch (Exception)
        {
            throw DicomServiceException.BadRequest("The request body is not a valid DICOM JSON dataset.");
        }

        if (datasets.Count != 1)
        {
            throw DicomServiceException.BadRequest("Exactly one dataset is expected in the request body.");
        }

        return datasets[0].NotValidated();
    }

    private static DicomDataset ForResponse(string json)
    {
        var dataset = DicomJson.Deserialize(json);
        dataset.Remove(DicomTag.TransactionUID);
        return dataset;
    }

    private static void Apply(WorkitemEntity entity, DicomDataset ds, DateTime now)
    {
        string? Code(DicomTag sequence)
        {
            if (ds.TryGetSequence(sequence, out var seq) && seq.Items.Count > 0)
            {
                return DicomText.Normalize(DicomText.GetString(seq.Items[0], DicomTag.CodeValue));
            }

            return null;
        }

        string? FromRequest(DicomTag tag)
        {
            if (ds.TryGetSequence(DicomTag.ReferencedRequestSequence, out var seq) && seq.Items.Count > 0)
            {
                return DicomText.Normalize(DicomText.GetString(seq.Items[0], tag));
            }

            return null;
        }

        entity.ProcedureStepState = DicomText.GetString(ds, DicomTag.ProcedureStepState)?.ToUpperInvariant() ?? ProcedureStepStates.Scheduled;
        entity.PatientName = DicomText.NormalizePersonName(DicomText.GetString(ds, DicomTag.PatientName));
        entity.PatientNameWords = DicomText.PersonNameWords(DicomText.GetString(ds, DicomTag.PatientName));
        entity.PatientId = DicomText.Normalize(DicomText.GetString(ds, DicomTag.PatientID));
        entity.StudyInstanceUid = DicomText.GetString(ds, DicomTag.StudyInstanceUID);
        entity.ScheduledProcedureStepStartDateTime = DicomText.GetString(ds, DicomTag.ScheduledProcedureStepStartDateTime);
        entity.AccessionNumber = FromRequest(DicomTag.AccessionNumber);
        entity.RequestedProcedureId = FromRequest(DicomTag.RequestedProcedureID);
        entity.ScheduledStationNameCode = Code(DicomTag.ScheduledStationNameCodeSequence);
        entity.ScheduledStationClassCode = Code(DicomTag.ScheduledStationClassCodeSequence);
        entity.ScheduledStationGeographicLocationCode = Code(DicomTag.ScheduledStationGeographicLocationCodeSequence);
        entity.DatasetJson = DicomJson.Serialize(ds);
        entity.LastUpdated = now;
    }

    private sealed class ParameterSwap(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
