namespace Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;

/// <summary>
/// The connection accepted the credentials and is waiting for its Catalog.Channel to exist.
/// </summary>
public class ConnectChannelResponse
{
    public Guid ConnectionId { get; set; }

    public Guid ChannelId { get; set; }

    public CatalogCardState State { get; set; }
}
