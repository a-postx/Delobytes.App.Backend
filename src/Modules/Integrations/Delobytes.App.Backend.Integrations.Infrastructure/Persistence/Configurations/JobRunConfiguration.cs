using Delobytes.App.Backend.Integrations.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Integrations.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for JobRun.
/// </summary>
public class JobRunConfiguration : IEntityTypeConfiguration<JobRun>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<JobRun> builder)
    {
        builder.ToTable("JobRuns");

        builder.HasKey(j => j.Id);

        builder.Property(j => j.ConnectionId)
            .IsRequired();

        builder.Property(j => j.JobType)
            .IsRequired()
            .HasConversion<int>();

        builder.Property(j => j.Status)
            .IsRequired()
            .HasConversion<int>();

        builder.Property(j => j.RequestedByUserId);

        builder.Property(j => j.CreatedAt)
            .IsRequired();

        builder.Property(j => j.StartedAt);

        builder.Property(j => j.CompletedAt);

        builder.Property(j => j.Error)
            .HasMaxLength(2000);

        builder.Property(j => j.RecordsCreated)
            .IsRequired();

        builder.Property(j => j.RecordsUpdated)
            .IsRequired();

        builder.Property(j => j.RecordsSkipped)
            .IsRequired();

        builder.Property(j => j.RecordsFailed)
            .IsRequired();

        builder.Property(j => j.NotBefore);

        builder.Property(j => j.ExpectedBatchCount);

        // Worker query: pick Pending jobs for a tenant within its parallelism limit.
        builder.HasIndex(j => new { j.ConnectionId, j.JobType, j.Status })
            .HasDatabaseName("IX_JobRuns_ConnectionId_JobType_Status");

        // Watchdog query: Running jobs older than a timeout threshold, across all tenants.
        builder.HasIndex(j => new { j.Status, j.StartedAt })
            .HasDatabaseName("IX_JobRuns_Status_StartedAt");

        // Sync status page: latest run per (connection, job type), newest first.
        builder.HasIndex(j => new { j.ConnectionId, j.JobType, j.CreatedAt, j.Id })
            .IsDescending(false, false, true, true)
            .HasDatabaseName("IX_JobRuns_ConnectionId_JobType_CreatedAt_Id");

        // Sync status page: last successful run per (connection, job type). Filtered to Success
        // only, because the partial index is far smaller than the whole append-only history.
        builder.HasIndex(j => new { j.ConnectionId, j.JobType, j.CompletedAt })
            .IsDescending(false, false, true)
            .HasFilter("\"Status\" = 2")
            .HasDatabaseName("IX_JobRuns_ConnectionId_JobType_SuccessCompletedAt");

        // Jobs history page: tenant-scoped listing ordered newest first.
        builder.HasIndex("TenantId", nameof(JobRun.CreatedAt), nameof(JobRun.Id))
            .IsDescending(false, true, true)
            .HasDatabaseName("IX_JobRuns_TenantId_CreatedAt_Id");

        // Enforces "at most one Running job per (ConnectionId, JobType)" at the database level;
        // Pending runs may queue up freely and wait for the slot. Status is mapped as int: 0=Pending,
        // 1=Running (see JobStatus enum). The worker claims a Pending row by atomically switching it
        // to Running; the loser of a concurrent claim hits this index and leaves the row Pending.
        builder.HasIndex(j => new { j.ConnectionId, j.JobType })
            .IsUnique()
            .HasDatabaseName("IX_JobRuns_ActivePerConnectionType")
            .HasFilter("\"Status\" = 1");

        builder.HasOne(j => j.Connection)
            .WithMany()
            .HasForeignKey(j => j.ConnectionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
