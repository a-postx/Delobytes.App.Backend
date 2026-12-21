namespace Delobytes.App.Backend.Integrations.Application.Models;

/// <summary>
/// Which part of the seller's catalogue a state pass walks. A channel may expose several passes;
/// together they describe every card that still exists in the channel.
/// </summary>
public enum ProductStateScope
{
    /// <summary>All non-archived cards, including hidden and out-of-stock ones.</summary>
    All = 1,

    /// <summary>Cards archived in the channel.</summary>
    Archived = 2,

    /// <summary>Cards in the channel's trash bin (Wildberries).</summary>
    Trashed = 3,
}
