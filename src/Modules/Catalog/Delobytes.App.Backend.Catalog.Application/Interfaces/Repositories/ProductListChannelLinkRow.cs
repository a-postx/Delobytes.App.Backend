using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

/// <summary>
/// The identity of a product's link to an external card. Channel-owned card text and the link's own
/// barcodes and photos are read by the channels tab, not by the list.
/// </summary>
public sealed class ProductListChannelLinkRow
{
    /// <summary>Gets or sets the parent product identifier used to attach the row.</summary>
    public Guid ProductId { get; set; }

    /// <summary>Gets or sets the channel identifier.</summary>
    public Guid ChannelId { get; set; }

    /// <summary>Gets or sets the channel name.</summary>
    public string ChannelName { get; set; } = default!;

    /// <summary>Gets or sets the system channel template code; null for a custom channel.</summary>
    public string? ChannelCode { get; set; }

    /// <summary>Gets or sets the external product identifier in the channel.</summary>
    public string ExternalProductId { get; set; } = default!;

    /// <summary>Gets or sets the seller's article as the channel reports it.</summary>
    public string? ExternalSku { get; set; }

    /// <summary>Gets or sets the card name as the channel reports it.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the card description as the channel reports it.</summary>
    public string? Description { get; set; }

    /// <summary>Gets or sets when the link was last synchronised, if ever.</summary>
    public DateTimeOffset? LastSyncedAt { get; set; }

    /// <summary>Gets or sets a value indicating whether the card was present in the channel listing.</summary>
    public bool IsActive { get; set; }

    /// <summary>Gets or sets the card's lifecycle status in the channel.</summary>
    public ChannelProductStatus Status { get; set; }

    /// <summary>Gets or sets the status in the channel's native form.</summary>
    public string? ExternalStatus { get; set; }
}
