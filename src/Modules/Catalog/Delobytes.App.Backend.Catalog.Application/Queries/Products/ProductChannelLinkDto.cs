using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Queries.Products;

/// <summary>
/// Link between a product and its external card on a sales channel (ChannelProduct), as
/// exposed through the API. Shared by the product list and single-product queries.
///
/// Everything here is channel-owned and read-only: the values describe what the marketplace
/// reports about the card and are refreshed by every import. Product fields (name, description,
/// SKU, canonical packing unit) are the catalogue's own and stay canonical; a channel value never
/// promotes itself into them.
/// </summary>
public class ProductChannelLinkDto
{
    public Guid ChannelId { get; set; }

    public string ChannelName { get; set; } = default!;

    /// <summary>System channel template code ("wildberries", "ozon", "yandex.kit"), or null for a custom channel.</summary>
    public string? ChannelCode { get; set; }

    /// <summary>External product identifier in the marketplace/channel system (e.g. nmID for WB).</summary>
    public string ExternalProductId { get; set; } = default!;

    /// <summary>
    /// The seller's own article for this card as the channel reports it (<c>vendorCode</c> for
    /// Wildberries, <c>offer_id</c> for Ozon). It is not a mirror of the internal SKU.
    /// </summary>
    public string? ExternalSku { get; set; }

    /// <summary>
    /// Product name as the channel reports it. Read-only. Populated by the channel-links query only:
    /// the product card and the list identify a link without reproducing the channel's card text.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Product description as the channel reports it. Read-only. Populated by the channel-links
    /// query only, for the same reason as <see cref="Name"/>.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// The packing unit this channel reports, or <c>null</c> when the channel reported no complete
    /// dimension set.
    /// </summary>
    /// <remarks>
    /// Populated by the channel-links query only. Neither the product card nor the product list
    /// renders dimensions, so both leave it <c>null</c> instead of joining every channel unit on
    /// every catalogue request. A <c>null</c> here therefore means "not loaded", not "the channel
    /// reported nothing".
    /// </remarks>
    public PackingUnitDto? PackingUnit { get; set; }

    /// <summary>
    /// The barcodes this channel reports for the card.
    /// </summary>
    /// <remarks>
    /// Populated by the channel-links query only. The card and the list render link identifiers
    /// alone, and joining this collection on every card open would add two more includes for
    /// content the channels tab reads on demand. A <c>null</c> here therefore means "not loaded",
    /// not "the channel reports no barcode".
    /// </remarks>
    public List<ChannelProductBarcodeDto>? Barcodes { get; set; }

    /// <summary>
    /// The photos of the card's own gallery, ordered by display order with thumbnails first.
    /// </summary>
    /// <remarks>
    /// Populated by the channel-links query only, for the same reason as
    /// <see cref="Barcodes"/>. A <c>null</c> here means "not loaded"; an empty list means the
    /// channel reported no photos.
    /// </remarks>
    public List<ProductChannelPhotoDto>? Photos { get; set; }

    /// <summary>When this link was last synchronised with the channel, if ever.</summary>
    public DateTimeOffset? LastSyncedAt { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the card exists in the channel's catalogue at the
    /// last import — a channel-reported fact, not the user's decision to hide the product. That
    /// decision is <c>ProductItem.Status</c>.
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// Gets or sets the card's lifecycle status in the channel, normalised across marketplaces
    /// (<c>Active</c>, <c>Archived</c>, <c>Trashed</c>, <c>Unavailable</c>, <c>Unknown</c>).
    /// </summary>
    public ChannelProductStatus Status { get; set; }

    /// <summary>
    /// Gets or sets the status in the channel's native form, when the channel reported one.
    /// </summary>
    public string? ExternalStatus { get; set; }
}
