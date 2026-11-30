namespace Delobytes.App.Backend.Catalog.Domain.Enums;

/// <summary>
/// Which input defines the product cost on a given date. The two bases never overlap in time.
/// </summary>
public enum CostBasis
{
    /// <summary>Cost is calculated from the versioned composition, component prices and the work rate.</summary>
    Components = 0,

    /// <summary>Cost is a single figure entered by the user; the figure already includes labour.</summary>
    DirectCost = 1,
}
