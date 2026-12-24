using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Domain.Calculation;

/// <summary>
/// Pure product cost calculation over already-loaded inputs.
/// </summary>
public static class ProductCostAggregator
{
    /// <summary>
    /// Builds the breakdown of the single-figure basis. The buckets stay at zero rather than
    /// carrying the amount in <c>MaterialCost</c>: the figure is not a material cost, and filling a
    /// bucket with it would mislabel the split in the snapshot history and in the Finance cost fact.
    /// </summary>
    /// <param name="productId">Product the calculation was performed for.</param>
    /// <param name="asOf">Date the calculation refers to.</param>
    /// <param name="directCost">Effective single-figure cost.</param>
    /// <param name="compositionInForce">Whether a composition is also in force on the same date.</param>
    /// <returns>The direct-cost breakdown, with a conflict warning when both bases are in force.</returns>
    public static CostBreakdown CalculateDirect(
        Guid productId,
        DateOnly asOf,
        ProductDirectCost directCost,
        bool compositionInForce)
    {
        List<CostWarning> warnings = new List<CostWarning>();

        if (compositionInForce)
        {
            warnings.Add(new CostWarning(CostWarningReason.ConflictingCostBasis,
                AsOfDate: asOf));
        }

        return new CostBreakdown(
            productId,
            asOf,
            0m,
            0m,
            0m,
            0m,
            directCost.AmountPerUnit,
            Array.Empty<CostLine>(),
            warnings,
            CostBasis.DirectCost,
            directCost.AmountPerUnit);
    }

    /// <summary>
    /// Prices a composition and the assembly labour.
    /// </summary>
    /// <param name="productId">Product the calculation was performed for.</param>
    /// <param name="asOf">Date the calculation refers to.</param>
    /// <param name="bomLines">Composition positions with resolved components.</param>
    /// <param name="pricesByComponent">Effective component prices keyed by component identifier.</param>
    /// <param name="productWorkRate">Effective assembly output rate, or null when missing.</param>
    /// <param name="workRateVersion">Effective wage version, or null when missing.</param>
    /// <returns>The component-based breakdown.</returns>
    public static CostBreakdown CalculateComponents(
        Guid productId,
        DateOnly asOf,
        IReadOnlyList<CostCalculationLine> bomLines,
        IReadOnlyDictionary<Guid, ComponentPrice> pricesByComponent,
        ProductWorkRate? productWorkRate,
        WorkRateVersion? workRateVersion)
    {
        ArgumentNullException.ThrowIfNull(bomLines);
        ArgumentNullException.ThrowIfNull(pricesByComponent);

        List<CostWarning> warnings = new List<CostWarning>();

        // An empty input means the product had no composition at all on that date, which is
        // different from a composition whose positions could not be priced.
        if (bomLines.Count == 0)
        {
            warnings.Add(new CostWarning(CostWarningReason.BomMissing,
                AsOfDate: asOf));
        }

        decimal materialCost = 0m;
        decimal logisticsCost = 0m;
        decimal packagingCost = 0m;

        List<CostLine> lines = new List<CostLine>(bomLines.Count);

        foreach (CostCalculationLine bomLine in bomLines)
        {
            Component component = bomLine.Component;
            string componentName = component.Name;

            if (bomLine.Quantity <= 0m)
            {
                warnings.Add(new CostWarning(CostWarningReason.BomQuantityInvalid,
                    bomLine.ComponentId,
                    componentName,
                    bomLine.Quantity,
                    asOf));
            }

            pricesByComponent.TryGetValue(bomLine.ComponentId, out ComponentPrice? componentPrice);

            if (componentPrice == null)
            {
                warnings.Add(new CostWarning(CostWarningReason.ComponentPriceMissing,
                    bomLine.ComponentId,
                    componentName,
                    AsOfDate: asOf));
            }

            // A missing price yields a zero-priced line rather than an omitted one.
            decimal pricePerUnit = 0m;
            decimal lineTotal = 0m;

            if (componentPrice != null && componentPrice.Quantity <= 0m)
            {
                warnings.Add(new CostWarning(CostWarningReason.ComponentPriceQuantityInvalid,
                    bomLine.ComponentId,
                    componentName,
                    componentPrice.Quantity,
                    asOf));
            }
            else if (componentPrice != null)
            {
                // Multiplies first and divides last to avoid rounding drift.
                pricePerUnit = componentPrice.PricePerUnit / componentPrice.Quantity;
                lineTotal = bomLine.Quantity * componentPrice.PricePerUnit / componentPrice.Quantity;
            }

            lines.Add(new CostLine(
                bomLine.ComponentId,
                componentName,
                component.Category,
                bomLine.Quantity,
                pricePerUnit,
                lineTotal));

            switch (component.Category)
            {
                case ComponentCategory.Material:
                    materialCost += lineTotal;
                    break;
                case ComponentCategory.Logistics:
                    logisticsCost += lineTotal;
                    break;
                case ComponentCategory.Packaging:
                    packagingCost += lineTotal;
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Unknown component category {component.Category}.");
            }
        }

        LaborResolution labor = ResolveLabor(asOf, productWorkRate, workRateVersion, warnings);

        return new CostBreakdown(
            productId,
            asOf,
            materialCost,
            logisticsCost,
            packagingCost,
            labor.Cost,
            materialCost + logisticsCost + packagingCost + labor.Cost,
            lines,
            warnings,
            ProductWorkRateId: labor.ProductWorkRateId,
            WorkRateId: labor.WorkRateId,
            WorkRateVersionId: labor.WorkRateVersionId);
    }

    private static LaborResolution ResolveLabor(
        DateOnly asOf,
        ProductWorkRate? productWorkRate,
        WorkRateVersion? workRateVersion,
        List<CostWarning> warnings)
    {
        if (productWorkRate == null)
        {
            warnings.Add(new CostWarning(CostWarningReason.WorkRateMissing,
                AsOfDate: asOf));

            return LaborResolution.Empty;
        }

        if (workRateVersion == null)
        {
            warnings.Add(new CostWarning(CostWarningReason.WorkRateVersionMissing,
                AsOfDate: asOf));

            return new LaborResolution(
                0m,
                productWorkRate.Id,
                productWorkRate.WorkRateId,
                null);
        }

        if (productWorkRate.AssemblyRatePerDay <= 0)
        {
            warnings.Add(new CostWarning(CostWarningReason.WorkRateQuantityInvalid,
                AsOfDate: asOf));

            return new LaborResolution(
                0m,
                productWorkRate.Id,
                productWorkRate.WorkRateId,
                workRateVersion.Id);
        }

        return new LaborResolution(
            workRateVersion.DailyWage / productWorkRate.AssemblyRatePerDay,
            productWorkRate.Id,
            productWorkRate.WorkRateId,
            workRateVersion.Id);
    }

    private sealed record LaborResolution(
        decimal Cost,
        Guid? ProductWorkRateId,
        Guid? WorkRateId,
        Guid? WorkRateVersionId)
    {
        public static LaborResolution Empty { get; } = new LaborResolution(0m, null, null, null);
    }
}
