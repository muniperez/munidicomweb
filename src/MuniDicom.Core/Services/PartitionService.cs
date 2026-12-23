using Microsoft.EntityFrameworkCore;
using MuniDicom.Core.Data;
using MuniDicom.Core.Data.Entities;
using MuniDicom.Core.Dicom;
using MuniDicom.Core.Errors;

namespace MuniDicom.Core.Services;

public sealed class PartitionService(MuniDicomDbContext db, DatabaseWriteGate gate)
{
    public Task<List<PartitionEntity>> ListAsync(CancellationToken cancellationToken) =>
        db.Partitions.AsNoTracking().OrderBy(p => p.Key).ToListAsync(cancellationToken);

    public Task<PartitionEntity?> FindAsync(string name, CancellationToken cancellationToken)
    {
        DicomIdentifierValidator.ValidatePartitionName(name);
        return db.Partitions.AsNoTracking().FirstOrDefaultAsync(p => p.Name == name, cancellationToken);
    }

    /// <summary>Returns the partition or throws 404 (reads never create partitions).</summary>
    public async Task<PartitionEntity> GetRequiredAsync(string name, CancellationToken cancellationToken) =>
        await FindAsync(name, cancellationToken) ?? throw DicomServiceException.PartitionNotFound();

    /// <summary>Returns the partition, creating it on first write (Azure behaviour).</summary>
    public async Task<PartitionEntity> GetOrCreateAsync(string name, CancellationToken cancellationToken)
    {
        var existing = await FindAsync(name, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        using (await gate.AcquireAsync(cancellationToken))
        {
            existing = await FindAsync(name, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }

            var entity = new PartitionEntity { Name = name, CreatedDate = DateTime.UtcNow };
            db.Partitions.Add(entity);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                var raced = await FindAsync(name, cancellationToken);
                if (raced is null)
                {
                    throw;
                }

                return raced;
            }

            db.Entry(entity).State = EntityState.Detached;
            return entity;
        }
    }

    public async Task EnsureDefaultAsync(CancellationToken cancellationToken) =>
        await GetOrCreateAsync(DicomIdentifierValidator.DefaultPartitionName, cancellationToken);
}
