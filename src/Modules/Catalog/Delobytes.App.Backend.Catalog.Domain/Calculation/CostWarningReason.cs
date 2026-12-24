namespace Delobytes.App.Backend.Catalog.Domain.Calculation;

/// <summary>
/// Exact cause of a warning, so the application layer can compose the user-facing message without
/// the domain carrying text.
/// </summary>
public enum CostWarningReason
{
    /// <summary>The input composition is empty on the requested date.</summary>
    BomMissing,

    /// <summary>A BOM line has a zero or negative quantity.</summary>
    BomQuantityInvalid,

    /// <summary>A component has no price on the requested date.</summary>
    ComponentPriceMissing,

    /// <summary>The component price covers a zero or negative quantity.</summary>
    ComponentPriceQuantityInvalid,

    /// <summary>The product has no assembly output rate on the requested date.</summary>
    WorkRateMissing,

    /// <summary>The work rate version was not found on the requested date.</summary>
    WorkRateVersionMissing,

    /// <summary>The assembly output rate is zero or negative.</summary>
    WorkRateQuantityInvalid,

    /// <summary>A composition and a single-figure cost are both in force.</summary>
    ConflictingCostBasis,
}
