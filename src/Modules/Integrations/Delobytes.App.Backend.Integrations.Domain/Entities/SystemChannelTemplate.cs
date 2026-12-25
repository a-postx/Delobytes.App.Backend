namespace Delobytes.App.Backend.Integrations.Domain.Entities;

/// <summary>
/// Represents a system channel template (marketplace integration template).
/// </summary>
public class SystemChannelTemplate
{
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the unique code (e.g., "wildberries", "ozon").
    /// </summary>
    public string Code { get; set; } = default!;

    public string DisplayName { get; set; } = default!;

    /// <summary>
    /// Gets or sets the API base URL.
    /// Deprecated: use Endpoints collection for multi-domain channels.
    /// </summary>
    public string ApiBaseUrl { get; set; } = default!;

    public string ApiVersion { get; set; } = default!;

    /// <summary>
    /// Gets or sets the optional description.
    /// </summary>
    public string? Description { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<Connection> Connections { get; set; } = new List<Connection>();

    public ICollection<SystemChannelEndpoint> Endpoints { get; set; } = new List<SystemChannelEndpoint>();
}
