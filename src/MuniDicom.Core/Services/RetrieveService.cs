using System.Security.Cryptography;
using System.Text;
using FellowOakDicom;
using Microsoft.EntityFrameworkCore;
using MuniDicom.Core.Data;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Errors;
using MuniDicom.Core.Storage;

namespace MuniDicom.Core.Services;

/// <summary>Location of a stored instance and the facts needed to serve it.</summary>
public sealed record InstanceLocation(
    long Key,
    string PartitionName,
    string StudyInstanceUid,
    string SeriesInstanceUid,
    string SopInstanceUid,
    long Version,
    long? OriginalVersion,
    string TransferSyntaxUid,
    int NumberOfFrames,
    bool HasPixelData,
    int? InstanceNumber)
{
    public string BlobKey(bool original = false) =>
        BlobKeys.Instance(PartitionName, StudyInstanceUid, SeriesInstanceUid, SopInstanceUid, original && OriginalVersion is { } o ? o : Version);
}

/// <summary>WADO-RS lookups: resolves instances and opens their blobs.</summary>
public sealed class RetrieveService(MuniDicomDbContext db, IBlobStore blobs, PartitionService partitions, TempFiles tempFiles)
{
    public async Task<List<InstanceLocation>> GetInstancesAsync(string partitionName, string studyUid, string? seriesUid, string? sopUid, CancellationToken ct)
    {
        DicomIdentifierValidator.ValidateUid(studyUid, "StudyInstanceUID");
        if (seriesUid is not null)
        {
            DicomIdentifierValidator.ValidateUid(seriesUid, "SeriesInstanceUID");
        }

        if (sopUid is not null)
        {
            DicomIdentifierValidator.ValidateUid(sopUid, "SOPInstanceUID");
        }

        var partition = await partitions.GetRequiredAsync(partitionName, ct);
        var query = db.Instances.AsNoTracking().Where(i => i.PartitionKey == partition.Key && i.StudyInstanceUid == studyUid);
        if (seriesUid is not null)
        {
            query = query.Where(i => i.SeriesInstanceUid == seriesUid);
        }

        if (sopUid is not null)
        {
            query = query.Where(i => i.SopInstanceUid == sopUid);
        }

        var list = await query
            .OrderBy(i => i.SeriesKey).ThenBy(i => i.InstanceNumber).ThenBy(i => i.Key)
            .Select(i => new InstanceLocation(i.Key, partition.Name, i.StudyInstanceUid, i.SeriesInstanceUid, i.SopInstanceUid, i.Version,
                i.OriginalVersion, i.TransferSyntaxUid, i.NumberOfFrames, i.HasPixelData, i.InstanceNumber))
            .ToListAsync(ct);

        if (list.Count > 0)
        {
            return list;
        }

        if (seriesUid is null)
        {
            throw DicomServiceException.StudyNotFound();
        }

        var studyExists = await db.Studies.AnyAsync(s => s.PartitionKey == partition.Key && s.StudyInstanceUid == studyUid, ct);
        if (!studyExists)
        {
            throw DicomServiceException.StudyNotFound();
        }

        if (sopUid is null)
        {
            throw DicomServiceException.SeriesNotFound();
        }

        var seriesExists = await db.Instances.AnyAsync(i => i.PartitionKey == partition.Key && i.StudyInstanceUid == studyUid && i.SeriesInstanceUid == seriesUid, ct);
        throw seriesExists ? DicomServiceException.InstanceNotFound() : DicomServiceException.SeriesNotFound();
    }

    public async Task<Stream> OpenAsync(InstanceLocation instance, bool original, CancellationToken ct) =>
        await blobs.OpenReadAsync(instance.BlobKey(original), ct) ?? throw DicomServiceException.InstanceNotFound();

    public async Task<Stream> OpenSeekableAsync(InstanceLocation instance, bool original, CancellationToken ct) =>
        await tempFiles.ToSeekableAsync(await OpenAsync(instance, original, ct), ct);

    /// <summary>Opens and parses the instance (pixel data loaded on demand from a seekable stream).</summary>
    public async Task<(DicomFile File, Stream Stream)> OpenDicomAsync(InstanceLocation instance, bool original, CancellationToken ct)
    {
        var stream = await OpenSeekableAsync(instance, original, ct);
        try
        {
            var file = await DicomFile.OpenAsync(stream, FileReadOption.ReadLargeOnDemand);
            return (file, stream);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    /// <summary>Returns the metadata documents (dicom+json) and a strong ETag for the requested resource.</summary>
    public async Task<(string ETag, List<string> Documents)> GetMetadataAsync(
        string partitionName, string studyUid, string? seriesUid, string? sopUid, bool original, CancellationToken ct)
    {
        var instances = await GetInstancesAsync(partitionName, studyUid, seriesUid, sopUid, ct);
        var keys = instances.Select(i => i.Key).ToList();
        var etag = ComputeETag(instances, original);
        var documents = new List<string>(instances.Count);
        if (original && instances.Any(i => i.OriginalVersion is not null))
        {
            foreach (var instance in instances)
            {
                if (instance.OriginalVersion is null)
                {
                    documents.Add(await db.Instances.Where(i => i.Key == instance.Key).Select(i => i.MetadataJson).FirstAsync(ct));
                    continue;
                }

                var (file, stream) = await OpenDicomAsync(instance, original: true, ct);
                await using (stream)
                {
                    documents.Add(MetadataBuilder.BuildJson(file.Dataset));
                }
            }

            return (etag, documents);
        }

        var map = await db.Instances.AsNoTracking().Where(i => keys.Contains(i.Key)).Select(i => new { i.Key, i.MetadataJson }).ToDictionaryAsync(x => x.Key, x => x.MetadataJson, ct);
        documents.AddRange(instances.Where(i => map.ContainsKey(i.Key)).Select(i => map[i.Key]));
        return (etag, documents);
    }

    private static string ComputeETag(IEnumerable<InstanceLocation> instances, bool original)
    {
        var sb = new StringBuilder(original ? "o;" : "c;");
        foreach (var i in instances.OrderBy(i => i.Key))
        {
            sb.Append(i.Key).Append(':').Append(i.Version).Append(';');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return "\"" + Convert.ToHexStringLower(hash.AsSpan(0, 16)) + "\"";
    }
}
