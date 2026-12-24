namespace Delobytes.App.Backend.Catalog.Domain.Calculation;

/// <summary>
/// A single reason the calculated cost cannot be treated as complete. The domain records the cause
/// and the data behind it; the application layer turns it into a user-facing message.
/// </summary>
/// <param name="Reason">Exact cause used to build both the message and the warning kind.</param>
/// <param name="ComponentId">Component the warning belongs to, or null when it concerns the whole product.</param>
/// <param name="ComponentName">Component display name, when the warning belongs to a component.</param>
/// <param name="Quantity">Offending quantity or rate, when relevant.</param>
/// <param name="AsOfDate">Date the warning refers to.</param>
public sealed record CostWarning(
    CostWarningReason Reason,
    Guid? ComponentId = null,
    string? ComponentName = null,
    decimal? Quantity = null,
    DateOnly? AsOfDate = null)
{
    /// <summary>Gets the machine-readable warning kind derived from <see cref="Reason"/>.</summary>
    public CostWarningType Type
    {
        get
        {
            return Reason switch
            {
                CostWarningReason.BomMissing => CostWarningType.MissingBom,
                CostWarningReason.BomQuantityInvalid => CostWarningType.InvalidQuantity,
                CostWarningReason.ComponentPriceMissing => CostWarningType.MissingComponentPrice,
                CostWarningReason.ComponentPriceQuantityInvalid => CostWarningType.InvalidComponentPriceQuantity,
                CostWarningReason.WorkRateMissing => CostWarningType.MissingWorkRate,
                CostWarningReason.WorkRateVersionMissing => CostWarningType.MissingWorkRate,
                CostWarningReason.WorkRateQuantityInvalid => CostWarningType.InvalidQuantity,
                CostWarningReason.ConflictingCostBasis => CostWarningType.ConflictingCostBasis,
                _ => throw new InvalidOperationException($"Unsupported cost warning reason {Reason}."),
            };
        }
    }
}
