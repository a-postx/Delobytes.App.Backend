namespace Delobytes.App.Backend.Finance.Contracts.Events;

/// <summary>
/// One sold order line whose production cost is requested as of the sale date.
/// </summary>
public record SaleCostRequestLine
{
    public Guid OrderLineId { get; init; }

    public Guid ChannelId { get; init; }

    public string ExternalProductId { get; init; } = default!;

    public Guid? ChannelProductId { get; init; }

    /// <summary>
    /// Gets the ordered quantity the line was registered with.
    /// </summary>
    public int Quantity { get; init; }

    /// <summary>
    /// Gets the tenant-local date the sale was recognized on.
    /// </summary>
    public DateOnly SaleDate { get; init; }
}

/// <summary>
/// Published by Finance after a sale is attributed to an order line. Catalog resolves the production
/// cost on <see cref="SaleCostRequestLine.SaleDate"/> and answers with the existing
/// <c>OrderLineCostsResolvedEvent</c>.
/// </summary>
public record OrderLineSaleCostRequestedEvent
{
    public List<SaleCostRequestLine> Lines { get; init; } = new();
}
