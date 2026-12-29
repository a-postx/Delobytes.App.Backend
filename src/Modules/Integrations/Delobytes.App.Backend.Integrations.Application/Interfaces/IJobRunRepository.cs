using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;

namespace Delobytes.App.Backend.Integrations.Application.Interfaces;

/// <summary>
/// Repository interface for the JobRun aggregate (common execution metadata shared by
/// every background job type).
/// </summary>
public interface IJobRunRepository
{
    /// <summary>
    /// Finds a job run by primary key.
    /// </summary>
    public Task<JobRun?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a new job run and persists it.
    /// </summary>
    public Task<JobRun> CreateAsync(JobRun jobRun, CancellationToken cancellationToken);

    /// <summary>
    /// Persists changes made to an existing job run.
    /// </summary>
    public Task UpdateAsync(JobRun jobRun, CancellationToken cancellationToken);

    /// <summary>
    /// Persists changes made to an existing job run, reporting a stale concurrency token instead of
    /// throwing one. Returns false when another writer saved the same run first, which is the case
    /// two completion deliveries of the same orders import race for; the loser must step aside.
    /// </summary>
    public Task<bool> TryUpdateAsync(JobRun jobRun, CancellationToken cancellationToken);

    /// <summary>
    /// Returns a filtered, optionally paged set of job runs for the current tenant plus the
    /// total number of matching rows (counted before paging).
    /// </summary>
    /// <param name="jobTypes">Optional job type filter; null or empty means "all types".</param>
    /// <param name="connectionId">Optional connection filter; null means "all connections".</param>
    /// <param name="statuses">Optional status filter; null or empty means "all statuses".</param>
    /// <param name="skip">Rows to skip, or null for no paging.</param>
    /// <param name="take">Page size, or null for no paging.</param>
    /// <param name="sortBy">Sort key; only "createdAt" is supported.</param>
    /// <param name="descending">Sort direction; defaults to newest first for the chosen key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<(int TotalCount, List<JobRun> Items)> GetPagedAsync(
        JobType[]? jobTypes,
        Guid? connectionId,
        JobStatus[]? statuses,
        int? skip,
        int? take,
        string? sortBy,
        bool descending,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns true when a Pending or Running job run already exists for the given
    /// connection and job type.
    /// </summary>
    public Task<bool> HasActiveJobAsync(Guid connectionId, JobType jobType, CancellationToken cancellationToken);

    /// <summary>
    /// Returns true when a Pending or Running orders job (any schema: FBO or FBS) exists for the
    /// given Ozon connection.
    /// </summary>
    public Task<bool> HasActiveOzonOrdersJobAsync(Guid connectionId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns true when a Running orders job (any schema: FBO or FBS) exists for the given Ozon
    /// connection. The worker checks it before dispatching a queued orders run so FBO and FBS
    /// never execute concurrently.
    /// </summary>
    public Task<bool> HasRunningOzonOrdersJobAsync(Guid connectionId, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically claims a Pending job run for execution: switches it to Running, stamps
    /// <paramref name="startedAt"/>, clears NotBefore and returns true. Returns false when the row
    /// is already claimed or is no longer Pending; a concurrent claim for the same
    /// (ConnectionId, JobType) is rejected by the Running-only unique index.
    /// </summary>
    public Task<bool> TryStartPendingAsync(Guid jobRunId, DateTimeOffset startedAt, CancellationToken cancellationToken);

    /// <summary>
    /// Returns a job run claimed for dispatch back to Pending when its event could not be
    /// published, so the next worker tick can retry it.
    /// </summary>
    public Task RevertStartAsync(Guid jobRunId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns up to <paramref name="limit"/> Pending job runs for the given tenant that are
    /// due (<c>NotBefore == null || NotBefore &lt;= now</c>), ordered by creation date
    /// ascending, for the worker to pick up.
    /// </summary>
    public Task<List<JobRun>> GetPendingJobsAsync(
        Guid tenantId, int limit, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Returns true when a Pending job run other than <paramref name="excludeJobRunId"/> already
    /// exists for the given connection and job type. Used before creating a continuation run so
    /// a redelivered message cannot create a duplicate.
    /// </summary>
    public Task<bool> HasPendingJobAsync(
        Guid connectionId, JobType jobType, Guid excludeJobRunId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the number of Running job runs for the given tenant, used by the worker to
    /// compute how many additional Pending job runs fit within the tenant's configured
    /// parallelism limit.
    /// </summary>
    public Task<int> CountRunningJobsAsync(Guid tenantId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns every Running job run (across all tenants) started before
    /// <paramref name="threshold"/>, for the watchdog to reconcile stuck jobs.
    /// </summary>
    public Task<List<JobRun>> GetRunningJobsOlderThanAsync(DateTimeOffset threshold, CancellationToken cancellationToken);

    /// <summary>
    /// Returns every Pending job run (across all tenants) that has been waiting since before
    /// <paramref name="createdBefore"/> and is not deferred to a future instant, for the watchdog to
    /// reconcile runs that were never dispatched. The waiting period starts at <c>NotBefore</c> when
    /// the row carries one, so a run deferred by the rate limiter is measured from the end of its
    /// deferral rather than from its creation. A row whose <c>NotBefore</c> is still ahead of
    /// <paramref name="now"/> is waiting on purpose and is never returned.
    /// </summary>
    /// <param name="createdBefore">Threshold the waiting period must fall before.</param>
    /// <param name="now">Current instant, used to exclude deferrals that are still ahead.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<List<JobRun>> GetPendingJobsOlderThanAsync(
        DateTimeOffset createdBefore,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Creates the type-specific ProductsImport row linked to an existing JobRun and persists it.
    /// </summary>
    public Task CreateProductsImportJobAsync(ProductsImportJob job, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a job run by primary key with the related Connection (and its SystemChannelTemplate)
    /// loaded, for consumers that need to call out to the channel's API client.
    /// </summary>
    public Task<JobRun?> GetByIdWithConnectionAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the current Status directly from the database, bypassing any tracked/cached
    /// instance of the job run. Used by long-running consumers to detect a cancellation
    /// requested concurrently while a page/batch is in flight.
    /// </summary>
    public Task<JobStatus> GetStatusAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the expected batch count directly from the database, bypassing any tracked instance
    /// of the job run. The aggregator needs it because
    /// <c>OrdersImportFetchCompletedEvent</c> can be consumed between a batch result's load of the
    /// run and its finalisation check, and a tracked instance would still report the old value.
    /// Null means no completion event has recorded the threshold yet; the aggregator then falls
    /// back to the run's checkpoint, which the orchestrator writes first.
    /// </summary>
    public Task<int?> GetExpectedBatchCountAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Returns true when a batch result with the given MessageId already exists (idempotency check).
    /// </summary>
    public Task<bool> BatchResultExistsAsync(Guid messageId, CancellationToken cancellationToken);

    public void AddBatchResult(JobRunBatchResult batchResult);

    /// <summary>
    /// Returns aggregated counters across all stored batch results for the given JobRun.
    /// </summary>
    public Task<JobRunBatchResultTotals> GetBatchResultTotalsAsync(Guid jobRunId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the number of batch result rows recorded so far for the given JobRun.
    /// Used by <c>ImportRunCompletion</c> to decide whether every expected batch
    /// (see <see cref="JobRun.ExpectedBatchCount"/>) has already been reported.
    /// </summary>
    public Task<int> CountBatchResultsAsync(Guid jobRunId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the latest run and the last successful run for every (connection, job type)
    /// pair of the given connections, for the sync status page.
    /// </summary>
    /// <param name="connectionIds">Connections to report on; an empty set yields no snapshots.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<List<JobRunSyncSnapshot>> GetSyncSnapshotsAsync(
        IReadOnlyCollection<Guid> connectionIds,
        CancellationToken cancellationToken);

    /// <summary>
    /// Persists all pending changes.
    /// </summary>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Freshness snapshot of one (connection, job type) pair built from the latest job runs.
/// </summary>
public sealed class JobRunSyncSnapshot
{
    public Guid ConnectionId { get; init; }

    public JobType JobType { get; init; }

    public JobStatus LastStatus { get; init; }

    /// <summary>
    /// Gets the most important status among all active runs of the pair: Running wins over
    /// Pending, and null means there is no active run.
    /// </summary>
    public JobStatus? ActiveStatus { get; init; }

    public DateTimeOffset? LastAttemptAt { get; init; }

    public string? LastError { get; init; }

    public int RecordsFailedLast { get; init; }

    public DateTimeOffset? LastSuccessAt { get; init; }
}

/// <summary>
/// Aggregated counters across all batch results for a single JobRun.
/// </summary>
public sealed class JobRunBatchResultTotals
{
    public int TotalProcessed { get; init; }
    public int TotalCreated { get; init; }
    public int TotalUpdated { get; init; }
    public int TotalSkipped { get; init; }
    public int TotalFailed { get; init; }
    public string? CombinedErrors { get; init; }
}
