using Microsoft.EntityFrameworkCore;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;

namespace MuniDicom.Core.Services;

public sealed record ChangeFeedItem(
    long Sequence,
    string PartitionName,
    string StudyInstanceUid,
    string SeriesInstanceUid,
    string SopInstanceUid,
    string Action,
    DateTime Timestamp,
    string State,
    string? MetadataJson);

/// <summary>Azure-style change feed over create/update/delete events.</summary>
public sealed class ChangeFeedService(MuniDicomDbContext db)
{
    /// <summary>
    /// v1 semantics: <paramref name="offset"/> is the sequence number to start after.
    /// v2 semantics (<paramref name="windowed"/>): entries within [start, end) and <paramref name="offset"/> skips that many entries.
    /// </summary>
    public async Task<List<ChangeFeedItem>> GetAsync(
        long offset, int limit, bool includeMetadata, DateTime? start, DateTime? end, bool windowed, string? partitionName, CancellationToken ct)
    {
        var query = db.ChangeFeed.AsNoTracking();
        if (partitionName is not null)
        {
            query = query.Where(c => c.PartitionName == partitionName);
        }

        if (windowed)
        {
            if (start is { } s)
            {
                query = query.Where(c => c.Timestamp >= s);
            }

            if (end is { } e)
            {
                query = query.Where(c => c.Timestamp < e);
            }

            query = query.OrderBy(c => c.Sequence).Skip((int)Math.Min(offset, int.MaxValue));
        }
        else
        {
            query = query.Where(c => c.Sequence > offset).OrderBy(c => c.Sequence);
        }

        var entries = await query.Take(limit).ToListAsync(ct);
        return await ProjectAsync(entries, includeMetadata, ct);
    }

    public async Task<ChangeFeedItem?> GetLatestAsync(bool includeMetadata, string? partitionName, CancellationToken ct)
    {
        var query = db.ChangeFeed.AsNoTracking();
        if (partitionName is not null)
        {
            query = query.Where(c => c.PartitionName == partitionName);
        }

        var latest = await query.OrderByDescending(c => c.Sequence).FirstOrDefaultAsync(ct);
        return latest is null ? null : (await ProjectAsync([latest], includeMetadata, ct))[0];
    }

    private async Task<List<ChangeFeedItem>> ProjectAsync(List<ChangeFeedEntity> entries, bool includeMetadata, CancellationToken ct)
    {
        var sops = entries.Select(e => e.SopInstanceUid).Distinct().ToList();
        var current = await db.Instances.AsNoTracking()
            .Where(i => sops.Contains(i.SopInstanceUid))
            .Select(i => new { i.PartitionKey, i.StudyInstanceUid, i.SeriesInstanceUid, i.SopInstanceUid, i.Version, Metadata = includeMetadata ? i.MetadataJson : null })
            .ToListAsync(ct);
        var map = current.ToDictionary(i => (i.PartitionKey, i.StudyInstanceUid, i.SeriesInstanceUid, i.SopInstanceUid));

        return entries.Select(e =>
        {
            map.TryGetValue((e.PartitionKey, e.StudyInstanceUid, e.SeriesInstanceUid, e.SopInstanceUid), out var instance);
            var state = instance is null ? "deleted" : instance.Version == e.Version ? "current" : "replaced";
            var metadata = includeMetadata && instance is not null && e.Action != ChangeFeedAction.Delete ? instance.Metadata : null;
            return new ChangeFeedItem(e.Sequence, e.PartitionName, e.StudyInstanceUid, e.SeriesInstanceUid, e.SopInstanceUid,
                e.Action.ToString().ToLowerInvariant(), e.Timestamp, state, metadata);
        }).ToList();
    }
}
