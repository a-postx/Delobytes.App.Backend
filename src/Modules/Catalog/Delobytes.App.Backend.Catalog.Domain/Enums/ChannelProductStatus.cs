namespace Delobytes.App.Backend.Catalog.Domain.Enums;

/// <summary>
/// Marketplace lifecycle status of a card as the channel reported it on the last import.
/// Describes what happens to the card in the channel; whether the card exists there at all is
/// reported separately by <see cref="Entities.ChannelProduct.IsActive"/>.
/// </summary>
public enum ChannelProductStatus
{
    /// <summary>The channel did not report a status, or the card is no longer present.</summary>
    Unknown = 0,

    /// <summary>The card is published and on sale.</summary>
    Active = 1,

    /// <summary>The card is archived in the channel.</summary>
    Archived = 2,

    /// <summary>The card is in the channel's trash bin (Wildberries).</summary>
    Trashed = 3,

    /// <summary>The card exists in the channel but is not on sale (hidden, out of stock, moderation).</summary>
    Unavailable = 4,
}
