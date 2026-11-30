namespace Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;

/// <summary>
/// Reason a cost breakdown is not complete.
/// </summary>
public enum CostWarningType
{
    /// <summary>No component price was effective on the requested date.</summary>
    MissingComponentPrice,

    /// <summary>No work rate or assembly output rate was effective on the requested date.</summary>
    MissingWorkRate,

    /// <summary>The product has no BOM version effective on the requested date.</summary>
    MissingBom,

    /// <summary>A quantity or rate is zero or negative, so the affected part of the cost is not computed.</summary>
    InvalidQuantity,

    /// <summary>The component price covers a zero or negative quantity, so no per-unit price exists.</summary>
    InvalidComponentPriceQuantity,

    /// <summary>
    /// Both cost bases are in force on the requested date: a composition and a single-figure cost.
    /// The write paths are meant to prevent this, so the warning reports a data defect instead of
    /// letting the calculation silently prefer or sum the two bases.
    /// </summary>
    ConflictingCostBasis,
}
