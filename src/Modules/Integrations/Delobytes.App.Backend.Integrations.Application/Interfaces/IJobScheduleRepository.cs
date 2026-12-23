using Delobytes.App.Backend.Integrations.Domain.Entities;

namespace Delobytes.App.Backend.Integrations.Application.Interfaces;

/// <summary>
/// Repository interface for JobSchedule (tenant-scoped cron schedule per connection/job type).
/// </summary>
public interface IJobScheduleRepository
{
    /// <summary>
    /// Returns every enabled schedule (across all tenants) whose NextRunAt is due at or before
    /// <paramref name="now"/>, for the scheduler to fire.
    /// </summary>
    public Task<List<JobSchedule>> GetDueSchedulesAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Returns every schedule of the given connections regardless of state.
    /// </summary>
    /// <param name="connectionIds">Connections to report on; an empty set yields an empty list.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<List<JobSchedule>> GetByConnectionIdsAsync(
        IReadOnlyCollection<Guid> connectionIds,
        CancellationToken cancellationToken);

    /// <summary>
    /// Persists changes made to an existing schedule (LastRunAt/NextRunAt advanced by the scheduler).
    /// </summary>
    public Task UpdateAsync(JobSchedule schedule, CancellationToken cancellationToken);

    /// <summary>
    /// Disables every enabled schedule of <paramref name="connectionId"/>, so a deactivated
    /// connection stops waking the scheduler once per cron occurrence. Persists the change.
    /// </summary>
    /// <param name="connectionId">Connection whose schedules should be disabled.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of schedules that were enabled and are now disabled.</returns>
    public Task<int> DisableForConnectionAsync(Guid connectionId, CancellationToken cancellationToken);

    /// <summary>
    /// Enables every disabled schedule of <paramref name="connectionId"/>, so a resumed connection
    /// starts firing again. Persists the change. <c>NextRunAt</c> is left as it was: a schedule paused
    /// for a while is due on the next tick, and the import jobs are watermark-driven, so the single
    /// catch-up run is harmless and usually wanted.
    /// </summary>
    /// <param name="connectionId">Connection whose schedules should be enabled.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of schedules that were disabled and are now enabled.</returns>
    public Task<int> EnableForConnectionAsync(Guid connectionId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the given schedules for a connection, skipping the (ConnectionId, JobType) pairs that
    /// already have one, and persists them in a single save.
    /// </summary>
    /// <param name="connectionId">Connection the schedules belong to.</param>
    /// <param name="schedules">Candidate schedules; their ConnectionId is expected to match.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of schedules actually created.</returns>
    public Task<int> AddMissingAsync(
        Guid connectionId,
        IReadOnlyList<JobSchedule> schedules,
        CancellationToken cancellationToken);
}
