using System.Text.Json;
using Delobytes.App.Backend.Contracts.Notifications;

namespace Delobytes.App.Backend.Notifications.Domain;

/// <summary>
/// A row in the email outbox. User-scoped rather than tenant-scoped: messages are enqueued by
/// anonymous flows before any tenant exists, and the dispatcher drains the whole row set from a
/// host-level scope with no tenant context.
/// </summary>
public sealed class EmailMessage
{
    /// <summary>
    /// Gets or sets the primary key.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the deduplication key (unique).
    /// </summary>
    public string DedupeKey { get; set; } = default!;

    /// <summary>
    /// Gets or sets the business purpose.
    /// </summary>
    public EmailPurpose Purpose { get; set; }

    /// <summary>
    /// Gets or sets the recipient email address.
    /// </summary>
    public string ToEmail { get; set; } = default!;

    /// <summary>
    /// Gets or sets the optional recipient display name.
    /// </summary>
    public string? ToName { get; set; }

    /// <summary>
    /// Gets or sets the template data as JSON.
    /// </summary>
    public JsonDocument TemplateData { get; set; } = default!;

    /// <summary>
    /// Gets or sets the delivery status.
    /// </summary>
    public EmailMessageStatus Status { get; set; }

    /// <summary>
    /// Gets or sets the number of send attempts so far.
    /// </summary>
    public int AttemptCount { get; set; }

    /// <summary>
    /// Gets or sets when the next send attempt may run.
    /// </summary>
    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>
    /// Gets or sets the last provider or transport error (no secrets).
    /// </summary>
    public string? LastError { get; set; }

    /// <summary>
    /// Gets or sets the provider message id when the send was accepted.
    /// </summary>
    public string? ProviderMessageId { get; set; }

    /// <summary>
    /// Gets or sets the creation instant.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the last update instant.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// Gets or sets when the message was accepted by the provider.
    /// </summary>
    public DateTimeOffset? SentAt { get; set; }
}
