namespace Delobytes.App.Backend.Finance.Application.Models;

/// <summary>
/// Sale facts of a P&amp;L line needed to decide whether a production cost has to be requested.
/// </summary>
public sealed record PnlLineSaleFact
{
    /// <summary>Gets the order line identifier.</summary>
    public Guid OrderLineId { get; init; }

    /// <summary>Gets the tenant-local date the line sold on, or null when no sale was recognized.</summary>
    public DateOnly? SaleDate { get; init; }

    /// <summary>Gets the number of units returned by the buyer.</summary>
    public int ReturnedQuantity { get; init; }
}
