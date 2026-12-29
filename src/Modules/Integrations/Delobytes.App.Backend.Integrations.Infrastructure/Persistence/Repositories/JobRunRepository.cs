using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Integrations.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of IJobRunRepository.
/// </summary>
public class JobRunRepository : IJobRunRepository
{
    private readonly IntegrationsDbContext _context;

    public JobRunRepository(IntegrationsDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public Task<JobRun?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        return _context.JobRuns.FirstOrDefaultAsync(j => j.Id == id, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<JobRun> CreateAsync(JobRun jobRun, CancellationToken cancellationToken)
    {
        _context.JobRuns.Add(jobRun);
        await _context.SaveChangesAsync(cancellationToken);
        return jobRun;
    }

    /// <inheritdoc/>
    public Task UpdateAsync(JobRun jobRun, CancellationToken cancellationToken)
    {
        _context.JobRuns.Update(jobRun);
        return _context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<bool> TryUpdateAsync(JobRun jobRun, CancellationToken cancellationToken)
    {
        _context.JobRuns.Update(jobRun);

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public async Task<(int TotalCount, List<JobRun> Items)> GetPagedAsync(
        JobType[]? jobTypes,
        Guid? connectionId,
        JobStatus[]? statuses,
        int? skip,
        int? take,
        string? sortBy,
        bool descending,
        CancellationToken cancellationToken)
    {
        IQueryable<JobRun> query = _context.JobRuns.AsNoTracking();

        if (jobTypes is { Length: > 0 })
        {
            // Materialised to a List because an array captured in the expression tree is not
            // translated reliably against the int-mapped enum column.
            List<JobType> typeList = jobTypes.Distinct().ToList();
            query = query.Where(j => typeList.Contains(j.JobType));
        }

        if (connectionId.HasValue)
        {
            query = query.Where(j => j.ConnectionId == connectionId.Value);
        }

        if (statuses is { Length: > 0 })
        {
            // Materialised to a List because an array captured in the expression tree is not
            // translated reliably against the int-mapped enum column.
            List<JobStatus> statusList = statuses.ToList();
            query = query.Where(j => statusList.Contains(j.Status));
        }

        int totalCount = await query.CountAsync(cancellationToken);

        query = ApplyOrdering(query, sortBy, descending);

        if (skip.HasValue)
        {
            query = query.Skip(skip.Value);
        }

        if (take.HasValue)
        {
            query = query.Take(take.Value);
        }

        List<JobRun> items = await query.ToListAsync(cancellationToken);

        return (totalCount, items);
    }

    private static IQueryable<JobRun> ApplyOrdering(IQueryable<JobRun> query, string? sortBy, bool descending)
    {
        // Whitelist only: a client string never reaches EF.Property or an expression build.
        // ThenBy(Id) keeps paging stable when the sort key has duplicates.
        return descending
            ? query.OrderByDescending(j => j.CreatedAt).ThenBy(j => j.Id)
            : query.OrderBy(j => j.CreatedAt).ThenBy(j => j.Id);
    }

    /// <inheritdoc/>
    public Task<bool> HasActiveJobAsync(Guid connectionId, JobType jobType, CancellationToken cancellationToken)
    {
        return _context.JobRuns.AnyAsync(
            j => j.ConnectionId == connectionId
                && j.JobType == jobType
                && (j.Status == JobStatus.Pending || j.Status == JobStatus.Running),
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<bool> HasActiveOzonOrdersJobAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        return _context.JobRuns.AnyAsync(
            j => j.ConnectionId == connectionId
                && (j.JobType == JobType.OzonOrdersImportFbo || j.JobType == JobType.OzonOrdersImportFbs)
                && (j.Status == JobStatus.Pending || j.Status == JobStatus.Running),
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<bool> HasRunningOzonOrdersJobAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        return _context.JobRuns.AnyAsync(
            j => j.ConnectionId == connectionId
                && (j.JobType == JobType.OzonOrdersImportFbo || j.JobType == JobType.OzonOrdersImportFbs)
                && j.Status == JobStatus.Running,
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<bool> TryStartPendingAsync(
        Guid jobRunId,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        JobRun? jobRun = await _context.JobRuns
            .FirstOrDefaultAsync(j => j.Id == jobRunId, cancellationToken);

        if (jobRun == null || jobRun.Status != JobStatus.Pending)
        {
            return false;
        }

        jobRun.Status = JobStatus.Running;
        jobRun.StartedAt = startedAt;
        jobRun.NotBefore = null;

        // RowVersion is the optimistic lock: two dispatchers reading the same Pending row race
        // here and only one save succeeds; the Running-only unique index is the second line of
        // defence for two different Pending rows of the same (ConnectionId, JobType).
        return await TryUpdateAsync(jobRun, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task RevertStartAsync(Guid jobRunId, CancellationToken cancellationToken)
    {
        JobRun? jobRun = await _context.JobRuns
            .FirstOrDefaultAsync(j => j.Id == jobRunId, cancellationToken);

        if (jobRun == null || jobRun.Status != JobStatus.Running)
        {
            return;
        }

        jobRun.Status = JobStatus.Pending;
        jobRun.StartedAt = null;
        jobRun.NotBefore = null;

        await UpdateAsync(jobRun, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<List<JobRun>> GetPendingJobsAsync(
        Guid tenantId, int limit, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The current ITenantContext already restricts the query via the global query filter;
        // the explicit TenantId comparison guards against a mismatched ambient context.
        return _context.JobRuns
            .Where(j => EF.Property<Guid>(j, "TenantId") == tenantId
                && j.Status == JobStatus.Pending
                && (j.NotBefore == null || j.NotBefore <= now))
            .OrderBy(j => j.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<bool> HasPendingJobAsync(
        Guid connectionId, JobType jobType, Guid excludeJobRunId, CancellationToken cancellationToken)
    {
        return _context.JobRuns.AnyAsync(
            j => j.ConnectionId == connectionId
                && j.JobType == jobType
                && j.Status == JobStatus.Pending
                && j.Id != excludeJobRunId,
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<int> CountRunningJobsAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        return _context.JobRuns
            .Where(j => EF.Property<Guid>(j, "TenantId") == tenantId && j.Status == JobStatus.Running)
            .CountAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<List<JobRun>> GetRunningJobsOlderThanAsync(DateTimeOffset threshold, CancellationToken cancellationToken)
    {
        // Watchdog must see every tenant's stuck jobs, not just the caller's current tenant.
        return _context.JobRuns
            .IgnoreQueryFilters()
            .Where(j => j.Status == JobStatus.Running && j.StartedAt != null && j.StartedAt < threshold)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<List<JobRun>> GetPendingJobsOlderThanAsync(
        DateTimeOffset createdBefore,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // Watchdog must see every tenant's stuck jobs, not just the caller's current tenant.
        // A row deferred to a future NotBefore is waiting on the rate limiter on purpose, so it is
        // not stuck and must not be failed while its deferral is still ahead. For a deferred row the
        // waiting period starts at NotBefore: a run parked for hours legitimately stays Pending long
        // after CreatedAt, and measuring from CreatedAt would fail it the moment the deferral ends.
        return _context.JobRuns
            .IgnoreQueryFilters()
            .Where(j => j.Status == JobStatus.Pending
                && (j.NotBefore ?? j.CreatedAt) < createdBefore
                && (j.NotBefore == null || j.NotBefore <= now))
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task CreateProductsImportJobAsync(ProductsImportJob job, CancellationToken cancellationToken)
    {
        _context.ProductsImportJobs.Add(job);
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<JobRun?> GetByIdWithConnectionAsync(Guid id, CancellationToken cancellationToken)
    {
        return _context.JobRuns
            .Include(j => j.Connection)
            .ThenInclude(c => c.SystemChannelTemplate)
            .FirstOrDefaultAsync(j => j.Id == id, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<JobStatus> GetStatusAsync(Guid id, CancellationToken cancellationToken)
    {
        // AsNoTracking bypasses the change tracker's identity map, so this always reflects
        // the database rather than an already-loaded (and possibly stale) tracked instance.
        return _context.JobRuns
            .AsNoTracking()
            .Where(j => j.Id == id)
            .Select(j => j.Status)
            .FirstAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<int?> GetExpectedBatchCountAsync(Guid id, CancellationToken cancellationToken)
    {
        // AsNoTracking for the same reason as GetStatusAsync: a tracked instance still carries the
        // value read before the completion event was applied.
        return _context.JobRuns
            .AsNoTracking()
            .Where(j => j.Id == id)
            .Select(j => j.ExpectedBatchCount)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public Task<bool> BatchResultExistsAsync(Guid messageId, CancellationToken cancellationToken)
    {
        return _context.JobRunBatchResults.AnyAsync(r => r.MessageId == messageId, cancellationToken);
    }

    /// <inheritdoc/>
    public void AddBatchResult(JobRunBatchResult batchResult)
    {
        _context.JobRunBatchResults.Add(batchResult);
    }

    /// <inheritdoc/>
    public async Task<JobRunBatchResultTotals> GetBatchResultTotalsAsync(Guid jobRunId, CancellationToken cancellationToken)
    {
        List<string?> errors = await _context.JobRunBatchResults
            .Where(r => r.JobRunId == jobRunId && r.ErrorMessage != null)
            .Select(r => r.ErrorMessage)
            .ToListAsync(cancellationToken);

        // Aggregate in a single query to avoid N+1.
        JobRunBatchResultTotals totals = await _context.JobRunBatchResults
            .Where(r => r.JobRunId == jobRunId)
            .GroupBy(r => r.JobRunId)
            .Select(g => new JobRunBatchResultTotals
            {
                TotalProcessed = g.Sum(r => r.RecordsProcessed),
                TotalCreated = g.Sum(r => r.RecordsCreated),
                TotalUpdated = g.Sum(r => r.RecordsUpdated),
                TotalSkipped = g.Sum(r => r.RecordsSkipped),
                TotalFailed = g.Sum(r => r.RecordsFailed),
                CombinedErrors = null,
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? new JobRunBatchResultTotals();

        List<string> nonNullErrors = errors
            .Where(e => e != null)
            .Select(e => e!)
            .ToList();

        // Truncate combined errors to 2000 chars to match DB column constraint.
        string? combinedErrors = nonNullErrors.Count > 0
            ? TruncateString(string.Join("; ", nonNullErrors), 2000)
            : null;

        return new JobRunBatchResultTotals
        {
            TotalProcessed = totals.TotalProcessed,
            TotalCreated = totals.TotalCreated,
            TotalUpdated = totals.TotalUpdated,
            TotalSkipped = totals.TotalSkipped,
            TotalFailed = totals.TotalFailed,
            CombinedErrors = combinedErrors,
        };
    }

    /// <inheritdoc/>
    public Task<int> CountBatchResultsAsync(Guid jobRunId, CancellationToken cancellationToken)
    {
        return _context.JobRunBatchResults.CountAsync(r => r.JobRunId == jobRunId, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<List<JobRunSyncSnapshot>> GetSyncSnapshotsAsync(
        IReadOnlyCollection<Guid> connectionIds,
        CancellationToken cancellationToken)
    {
        if (connectionIds.Count == 0)
        {
            return new List<JobRunSyncSnapshot>();
        }

        List<Guid> ids = connectionIds.ToList();

        // Two set-based queries instead of two per pair: aggregate the newest CreatedAt and the
        // last CompletedAt of a successful run per (connection, job type), then fetch the run rows
        // sitting at those CreatedAt instants.
        List<PairAggregate> aggregates = await _context.JobRuns
            .AsNoTracking()
            .Where(j => ids.Contains(j.ConnectionId))
            .GroupBy(j => new { j.ConnectionId, j.JobType })
            .Select(group => new PairAggregate
            {
                ConnectionId = group.Key.ConnectionId,
                JobType = group.Key.JobType,
                MaxCreatedAt = group.Max(j => j.CreatedAt),
                LastSuccessAt = group.Max(j => j.Status == JobStatus.Success ? j.CompletedAt : null),
            })
            .ToListAsync(cancellationToken);

        if (aggregates.Count == 0)
        {
            return new List<JobRunSyncSnapshot>();
        }

        List<DateTimeOffset> latestInstants = aggregates
            .Select(aggregate => aggregate.MaxCreatedAt)
            .Distinct()
            .ToList();

        List<LatestRunRow> candidates = await _context.JobRuns
            .AsNoTracking()
            .Where(j => ids.Contains(j.ConnectionId) && latestInstants.Contains(j.CreatedAt))
            .OrderByDescending(j => j.CreatedAt)
            .ThenByDescending(j => j.Id)
            .Select(j => new LatestRunRow
            {
                ConnectionId = j.ConnectionId,
                JobType = j.JobType,
                CreatedAt = j.CreatedAt,
                Status = j.Status,
                StartedAt = j.StartedAt,
                CompletedAt = j.CompletedAt,
                Error = j.Error,
                RecordsFailed = j.RecordsFailed,
            })
            .ToListAsync(cancellationToken);

        // Rows are ordered newest first, so the first row of a pair is its latest run.
        Dictionary<(Guid ConnectionId, JobType JobType), LatestRunRow> latestByPair =
            new Dictionary<(Guid, JobType), LatestRunRow>();

        foreach (LatestRunRow candidate in candidates)
        {
            latestByPair.TryAdd((candidate.ConnectionId, candidate.JobType), candidate);
        }

        // Statuses of every active run per pair: a pair may hold a Running run and a deferred
        // Pending one at the same time, and the stream must report Running in that case instead
        // of blindly following the newest row.
        List<ActiveRunRow> activeRows = await _context.JobRuns
            .AsNoTracking()
            .Where(j => ids.Contains(j.ConnectionId)
                && (j.Status == JobStatus.Pending || j.Status == JobStatus.Running))
            .Select(j => new ActiveRunRow
            {
                ConnectionId = j.ConnectionId,
                JobType = j.JobType,
                Status = j.Status,
            })
            .Distinct()
            .ToListAsync(cancellationToken);

        Dictionary<(Guid ConnectionId, JobType JobType), JobStatus> activeByPair =
            new Dictionary<(Guid, JobType), JobStatus>();

        foreach (ActiveRunRow activeRow in activeRows)
        {
            (Guid ConnectionId, JobType JobType) key = (activeRow.ConnectionId, activeRow.JobType);

            if (!activeByPair.TryGetValue(key, out JobStatus existing) || activeRow.Status == JobStatus.Running)
            {
                activeByPair[key] = activeRow.Status;
            }
        }

        List<JobRunSyncSnapshot> snapshots = new List<JobRunSyncSnapshot>(aggregates.Count);

        foreach (PairAggregate aggregate in aggregates)
        {
            if (!latestByPair.TryGetValue((aggregate.ConnectionId, aggregate.JobType), out LatestRunRow? latest))
            {
                continue;
            }

            JobStatus? activeStatus = activeByPair.TryGetValue(
                (aggregate.ConnectionId, aggregate.JobType),
                out JobStatus foundActiveStatus)
                ? foundActiveStatus
                : null;

            snapshots.Add(new JobRunSyncSnapshot
            {
                ConnectionId = aggregate.ConnectionId,
                JobType = aggregate.JobType,
                LastStatus = latest.Status,
                ActiveStatus = activeStatus,
                LastAttemptAt = latest.CompletedAt ?? latest.StartedAt ?? latest.CreatedAt,
                LastError = latest.Error,
                RecordsFailedLast = latest.RecordsFailed,
                LastSuccessAt = aggregate.LastSuccessAt,
            });
        }

        return snapshots;
    }

    /// <inheritdoc/>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        return _context.SaveChangesAsync(cancellationToken);
    }

    private static string TruncateString(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private sealed class PairAggregate
    {
        public Guid ConnectionId { get; init; }

        public JobType JobType { get; init; }

        public DateTimeOffset MaxCreatedAt { get; init; }

        public DateTimeOffset? LastSuccessAt { get; init; }
    }

    private sealed class LatestRunRow
    {
        public Guid ConnectionId { get; init; }

        public JobType JobType { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public JobStatus Status { get; init; }

        public DateTimeOffset? StartedAt { get; init; }

        public DateTimeOffset? CompletedAt { get; init; }

        public string? Error { get; init; }

        public int RecordsFailed { get; init; }
    }

    private sealed class ActiveRunRow
    {
        public Guid ConnectionId { get; init; }

        public JobType JobType { get; init; }

        public JobStatus Status { get; init; }
    }
}
