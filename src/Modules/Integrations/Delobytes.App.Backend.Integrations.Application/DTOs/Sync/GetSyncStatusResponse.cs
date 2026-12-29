namespace Delobytes.App.Backend.Integrations.Application.DTOs.Sync;

/// <summary>
/// Tenant-wide synchronization state: one row per connection and job type, computed on the
/// server so the client never derives staleness from the browser clock.
/// </summary>
public class GetSyncStatusResponse
{
    /// <summary>
    /// Gets or sets the server instant the answer was built at.
    /// </summary>
    public DateTimeOffset AsOf { get; set; }

    /// <summary>
    /// Gets or sets the streams, problems first.
    /// </summary>
    public List<SyncStreamDto> Streams { get; set; } = new List<SyncStreamDto>();
}

/// <summary>
/// Freshness and last run state of one connection/job type pair.
/// </summary>
public class SyncStreamDto
{
    public Guid ConnectionId { get; set; }

    public string TemplateCode { get; set; } = string.Empty;

    public string TemplateDisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the API job type token ("wb-orders-import", "products-import").
    /// </summary>
    public string JobType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the state token: "ok", "stale", "failed", "pending", "running", "no-schedule", "paused".
    /// </summary>
    public string State { get; set; } = string.Empty;

    public bool IsConnectionActive { get; set; }

    public DateTimeOffset? LastSuccessAt { get; set; }

    public DateTimeOffset? LastAttemptAt { get; set; }

    public string? LastStatus { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset? NextRunAt { get; set; }

    public bool HasSchedule { get; set; }

    public bool ScheduleEnabled { get; set; }

    public int RecordsFailedLast { get; set; }
}

/// <summary>
/// API tokens of <see cref="SyncStreamDto.State"/>.
/// </summary>
public static class SyncStreamStates
{
    public const string Ok = "ok";
    public const string Stale = "stale";
    public const string Failed = "failed";
    public const string Pending = "pending";
    public const string Running = "running";
    public const string NoSchedule = "no-schedule";
    public const string Paused = "paused";
}
