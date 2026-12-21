using Delobytes.App.Backend.Contracts.Catalog;

namespace Delobytes.App.Backend.Integrations.Contracts.Models;

/// <summary>
/// Channel-reported state of one product card, without the card's content. Used by the state pass
/// to reflect archive/trash/visibility changes on existing links without creating products.
/// </summary>
public record ChannelProductState
{
    /// <summary>
    /// Channel's identifier of the card, matching <c>ChannelProduct.ExternalProductId</c>
    /// (nmID for Wildberries, sku for Ozon).
    /// </summary>
    public string ExternalProductId { get; init; } = default!;

    /// <summary>
    /// Normalised lifecycle status of the card in the channel.
    /// </summary>
    public ChannelProductStatus Status { get; init; }

    /// <summary>
    /// Status in the channel's native form, kept for diagnostics and tooltips.
    /// </summary>
    public string? ExternalStatus { get; init; }
}
