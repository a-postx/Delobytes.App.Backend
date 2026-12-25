using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Integrations.Domain.Enums;

namespace Delobytes.App.Backend.Integrations.Domain.Entities;

/// <summary>
/// Represents a tenant-scoped connection to a marketplace channel.
/// </summary>
public class Connection : ITenantScoped
{
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the channel identifier (reference to Catalog.Channel).
    /// </summary>
    public Guid ChannelId { get; set; }

    public Guid SystemChannelTemplateId { get; set; }

    public string Name { get; set; } = default!;

    public string ApiKey { get; set; } = default!;

    /// <summary>
    /// Gets or sets the optional API secret.
    /// </summary>
    public string? ApiSecret { get; set; }

    /// <summary>
    /// Gets or sets optional JSON-serialized settings.
    /// </summary>
    public string? Settings { get; set; }

    /// <summary>
    /// Gets or sets the lifecycle status. Persisted; <see cref="IsActive"/> is derived from it.
    /// </summary>
    public ConnectionStatus Status { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the connection currently synchronizes the channel.
    /// </summary>
    /// <remarks>
    /// Compatibility facade over <see cref="Status"/>: the column is gone, but the readable predicate
    /// is still what call sites ask for. Writing it moves the connection between Active and Inactive.
    /// </remarks>
    public bool IsActive
    {
        get => Status == ConnectionStatus.Active;
        set => Status = value ? ConnectionStatus.Active : ConnectionStatus.Inactive;
    }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>
    /// Gets or sets the marketplace store/shop name.
    /// </summary>
    public string? CustomerName { get; set; }

    public string? CustomerLegalName { get; set; }

    /// <summary>
    /// Gets or sets the taxpayer identification number (INN).
    /// </summary>
    public string? CustomerInn { get; set; }

    /// <summary>
    /// Gets or sets how many runs in a row the channel rejected the stored credentials.
    /// </summary>
    /// <remarks>
    /// A channel can answer "the key has expired" once while its own side is broken, so one answer is
    /// not proof; only a repeated rejection stops the connection. A successful run and a key
    /// replacement reset the count, which is what keeps two rejections days apart from adding up.
    /// </remarks>
    public int ConsecutiveCredentialRejections { get; set; }

    /// <summary>
    /// Gets or sets the date and time when any job type last completed for this connection
    /// (Success, Failed or Cancelled). Null until the first job run finishes.
    /// </summary>
    public DateTimeOffset? LastSyncAt { get; set; }

    public SystemChannelTemplate SystemChannelTemplate { get; set; } = default!;
}
