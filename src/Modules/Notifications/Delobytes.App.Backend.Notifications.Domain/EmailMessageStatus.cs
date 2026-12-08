namespace Delobytes.App.Backend.Notifications.Domain;

/// <summary>
/// Lifecycle of an outbox email message.
/// </summary>
public enum EmailMessageStatus
{
    /// <summary>Awaits its next send attempt.</summary>
    Pending = 0,

    /// <summary>Claimed by the dispatcher and being sent.</summary>
    Sending = 1,

    /// <summary>Accepted by the provider.</summary>
    Sent = 2,

    /// <summary>Exhausted its retries and requires manual requeue.</summary>
    Failed = 3
}
