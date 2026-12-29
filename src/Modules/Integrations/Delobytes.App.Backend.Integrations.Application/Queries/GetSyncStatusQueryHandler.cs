using Delobytes.App.Backend.Integrations.Application.DTOs.Sync;
using Delobytes.App.Backend.Integrations.Application.Extensions;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Application.Jobs;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using MediatR;

namespace Delobytes.App.Backend.Integrations.Application.Queries;

/// <summary>
/// Tenant-wide synchronization status: last success, last attempt, schedule and staleness of every
/// connection/job type stream, computed on the server.
/// </summary>
public class GetSyncStatusQuery : IRequest<GetSyncStatusResponse>
{
}

/// <summary>
/// Freshness thresholds of a job type: a scheduled stream older than this is reported as stale.
/// </summary>
public static class SyncFreshnessPolicy
{
    private static readonly TimeSpan OrdersStaleAfter = TimeSpan.FromHours(6);
    private static readonly TimeSpan FinanceStaleAfter = TimeSpan.FromHours(52);

    /// <summary>
    /// Returns how long a stream may stay without a successful run, or null for manual streams
    /// that have no schedule and therefore no freshness contract.
    /// </summary>
    public static TimeSpan? GetStaleAfter(JobType jobType, bool hasSchedule)
    {
        if (!hasSchedule)
        {
            return null;
        }

        return jobType switch
        {
            JobType.WbFinanceReportImport => FinanceStaleAfter,
            JobType.OzonFinanceAccrualsImport => FinanceStaleAfter,
            _ => OrdersStaleAfter,
        };
    }
}

public class GetSyncStatusQueryHandler : IRequestHandler<GetSyncStatusQuery, GetSyncStatusResponse>
{
    private readonly IConnectionRepository _connectionRepository;
    private readonly IJobRunRepository _jobRunRepository;
    private readonly IJobScheduleRepository _scheduleRepository;
    private readonly IChannelJobTypeRegistry _jobTypeRegistry;
    private readonly TimeProvider _timeProvider;

    public GetSyncStatusQueryHandler(
        IConnectionRepository connectionRepository,
        IJobRunRepository jobRunRepository,
        IJobScheduleRepository scheduleRepository,
        IChannelJobTypeRegistry jobTypeRegistry,
        TimeProvider timeProvider)
    {
        _connectionRepository = connectionRepository;
        _jobRunRepository = jobRunRepository;
        _scheduleRepository = scheduleRepository;
        _jobTypeRegistry = jobTypeRegistry;
        _timeProvider = timeProvider;
    }

    public async Task<GetSyncStatusResponse> Handle(GetSyncStatusQuery request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<Connection> connections = await _connectionRepository.GetAllByTenantAsync(cancellationToken);

        // A tab is a marketplace, so the tenant can have several historical rows of the same
        // template after reconnects; only the current one (active first, then the latest) is shown,
        // matching the rule of the channel catalogue.
        List<Connection> currentConnections = connections
            .GroupBy(connection => connection.SystemChannelTemplateId)
            .Select(group => group
                .OrderByDescending(connection => connection.Status == ConnectionStatus.Active)
                .ThenByDescending(connection => connection.CreatedAt)
                .First())
            .ToList();

        List<Guid> currentConnectionIds = currentConnections
            .Select(connection => connection.Id)
            .ToList();

        List<JobSchedule> schedules = await _scheduleRepository
            .GetByConnectionIdsAsync(currentConnectionIds, cancellationToken);

        List<JobRunSyncSnapshot> snapshots = await _jobRunRepository
            .GetSyncSnapshotsAsync(currentConnectionIds, cancellationToken);

        // One schedule per (ConnectionId, JobType) is enforced by a unique index.
        Dictionary<(Guid ConnectionId, JobType JobType), JobSchedule> scheduleByKey = schedules
            .ToDictionary(schedule => (schedule.ConnectionId, schedule.JobType));

        Dictionary<(Guid ConnectionId, JobType JobType), JobRunSyncSnapshot> snapshotByKey = snapshots
            .ToDictionary(snapshot => (snapshot.ConnectionId, snapshot.JobType));

        Dictionary<string, List<JobType>> jobTypesByTemplate = new Dictionary<string, List<JobType>>(StringComparer.Ordinal);
        List<SyncStreamDto> streams = new List<SyncStreamDto>();

        foreach (Connection connection in currentConnections)
        {
            string templateCode = connection.SystemChannelTemplate?.Code ?? string.Empty;
            string templateDisplayName = connection.SystemChannelTemplate?.DisplayName ?? connection.Name;
            bool isConnectionActive = connection.Status == ConnectionStatus.Active;

            if (!jobTypesByTemplate.TryGetValue(templateCode, out List<JobType>? jobTypes))
            {
                jobTypes = GetJobTypes(templateCode);
                jobTypesByTemplate[templateCode] = jobTypes;
            }

            foreach (JobType jobType in jobTypes)
            {
                (Guid, JobType) key = (connection.Id, jobType);
                scheduleByKey.TryGetValue(key, out JobSchedule? schedule);
                snapshotByKey.TryGetValue(key, out JobRunSyncSnapshot? snapshot);

                bool hasSchedule = schedule != null;
                bool scheduleEnabled = schedule?.IsEnabled ?? false;

                streams.Add(new SyncStreamDto
                {
                    ConnectionId = connection.Id,
                    TemplateCode = templateCode,
                    TemplateDisplayName = templateDisplayName,
                    JobType = jobType.ToStringCamelCase(),
                    State = ResolveState(isConnectionActive, hasSchedule, scheduleEnabled, snapshot, jobType, now),
                    IsConnectionActive = isConnectionActive,
                    LastSuccessAt = snapshot?.LastSuccessAt,
                    LastAttemptAt = snapshot?.LastAttemptAt,
                    LastStatus = snapshot?.LastStatus.ToString(),
                    LastError = snapshot?.LastError,
                    NextRunAt = isConnectionActive && scheduleEnabled ? schedule?.NextRunAt : null,
                    HasSchedule = hasSchedule,
                    ScheduleEnabled = scheduleEnabled,
                    RecordsFailedLast = snapshot?.RecordsFailedLast ?? 0,
                });
            }
        }

        streams = streams
            .OrderBy(stream => StateSeverity(stream.State))
            .ThenBy(stream => stream.TemplateDisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(stream => stream.JobType, StringComparer.Ordinal)
            .ToList();

        return new GetSyncStatusResponse
        {
            AsOf = now,
            Streams = streams,
        };
    }

    private List<JobType> GetJobTypes(string templateCode)
    {
        List<JobType> jobTypes = new List<JobType>();

        jobTypes.AddRange(_jobTypeRegistry.GetJobTypes(templateCode, ChannelJobKind.OrdersImport));
        jobTypes.AddRange(_jobTypeRegistry.GetJobTypes(templateCode, ChannelJobKind.FinanceImport));
        jobTypes.AddRange(_jobTypeRegistry.GetJobTypes(templateCode, ChannelJobKind.ProductsImport));

        return jobTypes.Distinct().ToList();
    }

    private static string ResolveState(
        bool isConnectionActive,
        bool hasSchedule,
        bool scheduleEnabled,
        JobRunSyncSnapshot? snapshot,
        JobType jobType,
        DateTimeOffset now)
    {
        if (!isConnectionActive)
        {
            return SyncStreamStates.Paused;
        }

        if (snapshot?.ActiveStatus == JobStatus.Running)
        {
            return SyncStreamStates.Running;
        }

        if (snapshot?.ActiveStatus == JobStatus.Pending)
        {
            return SyncStreamStates.Pending;
        }

        if (snapshot?.LastStatus == JobStatus.Failed)
        {
            return SyncStreamStates.Failed;
        }

        if (!hasSchedule || !scheduleEnabled)
        {
            return SyncStreamStates.NoSchedule;
        }

        if (snapshot?.LastSuccessAt == null)
        {
            return SyncStreamStates.Stale;
        }

        TimeSpan? staleAfter = SyncFreshnessPolicy.GetStaleAfter(jobType, hasSchedule);

        if (staleAfter.HasValue && now - snapshot.LastSuccessAt.Value > staleAfter.Value)
        {
            return SyncStreamStates.Stale;
        }

        return SyncStreamStates.Ok;
    }

    private static int StateSeverity(string state)
    {
        // Manual streams have no schedule and no freshness contract, so they close the list.
        return state switch
        {
            SyncStreamStates.Failed => 0,
            SyncStreamStates.Stale => 1,
            SyncStreamStates.Paused => 2,
            SyncStreamStates.Pending => 3,
            SyncStreamStates.Running => 4,
            SyncStreamStates.Ok => 5,
            SyncStreamStates.NoSchedule => 6,
            _ => 7,
        };
    }
}
