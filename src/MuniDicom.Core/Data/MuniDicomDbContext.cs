using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MuniDicom.Core.Data.Entities;

namespace MuniDicom.Core.Data;

/// <summary>
/// Provider-neutral index database. Concrete subclasses exist per provider so each has its own migration set.
/// </summary>
public abstract class MuniDicomDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<PartitionEntity> Partitions => Set<PartitionEntity>();
    public DbSet<StudyEntity> Studies => Set<StudyEntity>();
    public DbSet<SeriesEntity> Series => Set<SeriesEntity>();
    public DbSet<InstanceEntity> Instances => Set<InstanceEntity>();
    public DbSet<ChangeFeedEntity> ChangeFeed => Set<ChangeFeedEntity>();
    public DbSet<OperationEntity> Operations => Set<OperationEntity>();
    public DbSet<ExtendedQueryTagEntity> ExtendedQueryTags => Set<ExtendedQueryTagEntity>();
    public DbSet<ExtendedQueryTagValueEntity> ExtendedQueryTagValues => Set<ExtendedQueryTagValueEntity>();
    public DbSet<ExtendedQueryTagErrorEntity> ExtendedQueryTagErrors => Set<ExtendedQueryTagErrorEntity>();
    public DbSet<WorkitemEntity> Workitems => Set<WorkitemEntity>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PartitionEntity>(e =>
        {
            e.ToTable("Partitions");
            e.HasKey(x => x.Key);
            e.Property(x => x.Name).HasMaxLength(64);
            e.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<StudyEntity>(e =>
        {
            e.ToTable("Studies");
            e.HasKey(x => x.Key);
            e.Property(x => x.StudyInstanceUid).HasMaxLength(64);
            e.HasIndex(x => new { x.PartitionKey, x.StudyInstanceUid }).IsUnique();
            e.HasIndex(x => new { x.PartitionKey, x.PatientId });
            e.HasIndex(x => new { x.PartitionKey, x.PatientName });
            e.HasIndex(x => new { x.PartitionKey, x.StudyDate });
            e.HasIndex(x => new { x.PartitionKey, x.AccessionNumber });
            e.HasMany(x => x.Series).WithOne(x => x.Study).HasForeignKey(x => x.StudyKey).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SeriesEntity>(e =>
        {
            e.ToTable("Series");
            e.HasKey(x => x.Key);
            e.Property(x => x.SeriesInstanceUid).HasMaxLength(64);
            e.HasIndex(x => new { x.StudyKey, x.SeriesInstanceUid }).IsUnique();
            e.HasIndex(x => new { x.PartitionKey, x.SeriesInstanceUid });
            e.HasIndex(x => new { x.PartitionKey, x.Modality });
        });

        modelBuilder.Entity<InstanceEntity>(e =>
        {
            e.ToTable("Instances");
            e.HasKey(x => x.Key);
            e.Property(x => x.StudyInstanceUid).HasMaxLength(64);
            e.Property(x => x.SeriesInstanceUid).HasMaxLength(64);
            e.Property(x => x.SopInstanceUid).HasMaxLength(64);
            e.Property(x => x.SopClassUid).HasMaxLength(64);
            e.Property(x => x.TransferSyntaxUid).HasMaxLength(64);
            e.HasIndex(x => new { x.PartitionKey, x.StudyInstanceUid, x.SeriesInstanceUid, x.SopInstanceUid }).IsUnique();
            e.HasIndex(x => x.StudyKey);
            e.HasIndex(x => x.SeriesKey);
            e.HasIndex(x => new { x.PartitionKey, x.SopInstanceUid });
            e.HasOne<SeriesEntity>().WithMany().HasForeignKey(x => x.SeriesKey).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<StudyEntity>().WithMany().HasForeignKey(x => x.StudyKey).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<ChangeFeedEntity>(e =>
        {
            e.ToTable("ChangeFeed");
            e.HasKey(x => x.Sequence);
            e.HasIndex(x => x.Timestamp);
            e.HasIndex(x => new { x.PartitionKey, x.StudyInstanceUid, x.SeriesInstanceUid, x.SopInstanceUid });
        });

        modelBuilder.Entity<OperationEntity>(e =>
        {
            e.ToTable("Operations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasMaxLength(32);
            e.Property(x => x.Status).HasMaxLength(32);
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<ExtendedQueryTagEntity>(e =>
        {
            e.ToTable("ExtendedQueryTags");
            e.HasKey(x => x.Key);
            e.Property(x => x.Path).HasMaxLength(64);
            e.Property(x => x.VR).HasMaxLength(2);
            e.Property(x => x.PrivateCreator).HasMaxLength(64);
            e.HasIndex(x => x.Path).IsUnique();
        });

        modelBuilder.Entity<ExtendedQueryTagValueEntity>(e =>
        {
            e.ToTable("ExtendedQueryTagValues");
            e.HasKey(x => x.Key);
            e.HasIndex(x => new { x.TagKey, x.TextValue });
            e.HasIndex(x => new { x.TagKey, x.NumberValue });
            e.HasIndex(x => x.StudyKey);
            e.HasIndex(x => x.SeriesKey);
            e.HasIndex(x => x.InstanceKey);
            e.HasOne<ExtendedQueryTagEntity>().WithMany().HasForeignKey(x => x.TagKey).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExtendedQueryTagErrorEntity>(e =>
        {
            e.ToTable("ExtendedQueryTagErrors");
            e.HasKey(x => x.Key);
            e.HasIndex(x => x.TagKey);
            e.HasOne<ExtendedQueryTagEntity>().WithMany().HasForeignKey(x => x.TagKey).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WorkitemEntity>(e =>
        {
            e.ToTable("Workitems");
            e.HasKey(x => x.Key);
            e.Property(x => x.WorkitemUid).HasMaxLength(64);
            e.Property(x => x.ProcedureStepState).HasMaxLength(16);
            e.HasIndex(x => new { x.PartitionKey, x.WorkitemUid }).IsUnique();
            e.HasIndex(x => new { x.PartitionKey, x.ProcedureStepState });
        });
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : DateTime.SpecifyKind(v.ToUniversalTime(), DateTimeKind.Utc),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

public sealed class SqliteMuniDicomDbContext(DbContextOptions<SqliteMuniDicomDbContext> options) : MuniDicomDbContext(options);

public sealed class PostgresMuniDicomDbContext(DbContextOptions<PostgresMuniDicomDbContext> options) : MuniDicomDbContext(options);
