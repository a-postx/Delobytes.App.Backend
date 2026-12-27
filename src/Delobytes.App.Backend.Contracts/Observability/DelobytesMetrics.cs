using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;

namespace Delobytes.App.Backend.Contracts.Observability;

/// <summary>
/// Business metrics published through the Delobytes.App.Backend meter.
/// </summary>
public static class DelobytesMetrics
{
    /// <summary>
    /// Name of the application meter.
    /// </summary>
    public const string MeterName = "Delobytes.App.Backend";

    private static readonly Meter Meter = new Meter(MeterName, "1.0.0");
    private static int _emailOutboxPending;

    /// <summary>
    /// Completed integration jobs.
    /// </summary>
    public static readonly Counter<long> JobsFinished = Meter.CreateCounter<long>(
        "delobytes.jobs.finished",
        unit: "{job}",
        description: "Finished integration jobs.");

    /// <summary>
    /// Duration of integration import runs.
    /// </summary>
    public static readonly Histogram<double> ImportDuration = Meter.CreateHistogram<double>(
        "delobytes.import.duration",
        unit: "s",
        description: "Duration of integration import runs.");

    /// <summary>
    /// Processed outbox email messages.
    /// </summary>
    public static readonly Counter<long> EmailsProcessed = Meter.CreateCounter<long>(
        "delobytes.emails.processed",
        unit: "{message}",
        description: "Processed outbox email messages.");

    /// <summary>
    /// Failed marketplace API requests.
    /// </summary>
    public static readonly Counter<long> ChannelRequestsFailed = Meter.CreateCounter<long>(
        "delobytes.channel.requests.failed",
        unit: "{request}",
        description: "Failed marketplace API requests.");

    /// <summary>
    /// Current number of pending outbox email messages.
    /// </summary>
    public static readonly ObservableGauge<int> EmailOutboxPending = Meter.CreateObservableGauge(
        "delobytes.email.outbox.pending",
        () => Volatile.Read(ref _emailOutboxPending),
        unit: "{message}",
        description: "Pending outbox email messages.");

    /// <summary>
    /// Created refresh-token sessions.
    /// </summary>
    public static readonly Counter<long> SessionsCreated = Meter.CreateCounter<long>(
        "delobytes.sessions.created",
        unit: "{session}",
        description: "Created refresh-token sessions.");

    /// <summary>
    /// Rejected session creation attempts.
    /// </summary>
    public static readonly Counter<long> SessionCreationsRejected = Meter.CreateCounter<long>(
        "delobytes.sessions.created.rejected",
        unit: "{request}",
        description: "Rejected session creation attempts.");

    /// <summary>
    /// Sessions revoked because the per-user active session limit was exceeded.
    /// </summary>
    public static readonly Counter<long> SessionsLimitEvicted = Meter.CreateCounter<long>(
        "delobytes.sessions.limit.evicted",
        unit: "{session}",
        description: "Sessions revoked because the per-user active session limit was exceeded.");

    /// <summary>
    /// Stale sessions and refresh tokens deleted by cleanup.
    /// </summary>
    public static readonly Counter<long> SessionCleanupDeleted = Meter.CreateCounter<long>(
        "delobytes.sessions.cleanup.deleted",
        unit: "{row}",
        description: "Stale sessions and refresh tokens deleted by cleanup.");

    /// <summary>
    /// Failed session cleanup sweeps.
    /// </summary>
    public static readonly Counter<long> SessionCleanupFailed = Meter.CreateCounter<long>(
        "delobytes.sessions.cleanup.failed",
        unit: "{sweep}",
        description: "Failed session cleanup sweeps.");

    /// <summary>
    /// Duration of session cleanup sweeps.
    /// </summary>
    public static readonly Histogram<double> SessionCleanupDuration = Meter.CreateHistogram<double>(
        "delobytes.sessions.cleanup.duration",
        unit: "s",
        description: "Duration of session cleanup sweeps.");

    /// <summary>
    /// Records a terminal job transition and its duration.
    /// </summary>
    /// <param name="jobType">Job type name.</param>
    /// <param name="status">Terminal job status name.</param>
    /// <param name="duration">Duration of the run.</param>
    public static void RecordJobFinished(string jobType, string status, TimeSpan duration)
    {
        TagList tags = new TagList
        {
            { "job.type", jobType },
            { "status", status },
        };

        JobsFinished.Add(1, in tags);

        if (duration > TimeSpan.Zero)
        {
            ImportDuration.Record(duration.TotalSeconds, in tags);
        }
    }

    /// <summary>
    /// Records one processed outbox email message.
    /// </summary>
    /// <param name="purpose">Email purpose name.</param>
    /// <param name="outcome">Outcome name: sent or failed.</param>
    public static void RecordEmailProcessed(string purpose, string outcome)
    {
        TagList tags = new TagList
        {
            { "purpose", purpose },
            { "outcome", outcome },
        };

        EmailsProcessed.Add(1, in tags);
    }

    /// <summary>
    /// Records one failed marketplace API request.
    /// </summary>
    /// <param name="channel">Channel code.</param>
    /// <param name="httpStatusCode">HTTP status code, or zero for a network failure.</param>
    public static void RecordChannelRequestFailed(string channel, int httpStatusCode)
    {
        TagList tags = new TagList
        {
            { "channel", channel },
            { "http.status", httpStatusCode.ToString(CultureInfo.InvariantCulture) },
        };

        ChannelRequestsFailed.Add(1, in tags);
    }

    /// <summary>
    /// Reports the current number of pending outbox email messages.
    /// </summary>
    /// <param name="pending">Pending message count.</param>
    public static void ReportEmailOutboxPending(int pending)
    {
        Volatile.Write(ref _emailOutboxPending, pending);
    }

    /// <summary>
    /// Records a created session and any sessions evicted to stay within the active limit.
    /// </summary>
    /// <param name="evictedSessions">Number of older sessions revoked during this creation.</param>
    public static void RecordSessionCreated(int evictedSessions)
    {
        SessionsCreated.Add(1);

        if (evictedSessions > 0)
        {
            SessionsLimitEvicted.Add(evictedSessions);
        }
    }

    /// <summary>
    /// Records a rejected session creation attempt.
    /// </summary>
    /// <param name="reason">Short rejection reason.</param>
    public static void RecordSessionCreationRejected(string reason)
    {
        TagList tags = new TagList
        {
            { "reason", reason },
        };

        SessionCreationsRejected.Add(1, in tags);
    }

    /// <summary>
    /// Records a completed session cleanup sweep.
    /// </summary>
    /// <param name="duration">Sweep duration.</param>
    /// <param name="deletedSessions">Deleted sessions.</param>
    /// <param name="deletedTokens">Deleted refresh tokens.</param>
    public static void RecordSessionCleanup(TimeSpan duration, int deletedSessions, int deletedTokens)
    {
        SessionCleanupDuration.Record(duration.TotalSeconds);

        if (deletedSessions > 0)
        {
            TagList sessionTags = new TagList
            {
                { "resource", "sessions" },
            };

            SessionCleanupDeleted.Add(deletedSessions, in sessionTags);
        }

        if (deletedTokens > 0)
        {
            TagList tokenTags = new TagList
            {
                { "resource", "tokens" },
            };

            SessionCleanupDeleted.Add(deletedTokens, in tokenTags);
        }
    }

    /// <summary>
    /// Records a failed session cleanup sweep.
    /// </summary>
    public static void RecordSessionCleanupFailed()
    {
        SessionCleanupFailed.Add(1);
    }
}
