using System.Globalization;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;

/// <summary>
/// Read-only product cost calculation.
/// Every input is resolved through a date-aware repository lookup, so a calculation repeated for a
/// past date returns the same figures even after prices, wages or the BOM have moved on.
/// </summary>
public class ProductCostCalculator : ICostCalculator
{
    private readonly IBomLineRepository _bomLineRepository;
    private readonly IComponentPriceRepository _componentPriceRepository;
    private readonly IProductWorkRateRepository _productWorkRateRepository;
    private readonly IWorkRateVersionRepository _workRateVersionRepository;
    private readonly IProductDirectCostRepository _directCostRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProductCostCalculator"/> class.
    /// </summary>
    /// <param name="bomLineRepository">Source of the product composition version.</param>
    /// <param name="componentPriceRepository">Source of component prices.</param>
    /// <param name="productWorkRateRepository">Source of the product assembly output rate.</param>
    /// <param name="workRateVersionRepository">Source of worker daily wages.</param>
    /// <param name="directCostRepository">Source of the single-figure cost versions.</param>
    public ProductCostCalculator(
        IBomLineRepository bomLineRepository,
        IComponentPriceRepository componentPriceRepository,
        IProductWorkRateRepository productWorkRateRepository,
        IWorkRateVersionRepository workRateVersionRepository,
        IProductDirectCostRepository directCostRepository)
    {
        _bomLineRepository = bomLineRepository;
        _componentPriceRepository = componentPriceRepository;
        _productWorkRateRepository = productWorkRateRepository;
        _workRateVersionRepository = workRateVersionRepository;
        _directCostRepository = directCostRepository;
    }

    /// <inheritdoc/>
    public async Task<CostBreakdown> CalculateAsync(Guid productId, DateOnly asOf, CancellationToken ct)
    {
        ProductDirectCost? directCost = await _directCostRepository.GetEffectiveAtAsync(productId, asOf, ct);

        if (directCost != null)
        {
            // Both bases in force is a data defect the write paths are meant to prevent, not to
            // resolve: charging the figure and the composition at once would double the cost, while
            // silently preferring one of them would hide the defect. The figure is reported as the
            // total because it is the user's explicit statement, but the breakdown is marked
            // incomplete so the P&L coverage diagnostics treat it as unreliable.
            bool compositionInForce = await _bomLineRepository.ExistsEffectiveAtAsync(productId, asOf, ct);

            if (compositionInForce)
            {
                List<CostWarning> conflictWarnings = new List<CostWarning>
                {
                    new CostWarning(
                        CostWarningType.ConflictingCostBasis,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "На дату {0} у товара одновременно заданы состав и единая себестоимость.",
                            asOf),
                        null),
                };

                return BuildDirect(productId, asOf, directCost, conflictWarnings);
            }

            // No composition read and no work rate read: the figure is complete by definition and
            // labour is already inside it. Skipping both is also what keeps a single-figure product
            // from being reported as incomplete over a work rate it does not need.
            return BuildDirect(productId, asOf, directCost, new List<CostWarning>());
        }

        IReadOnlyList<BomLine> bomLines = await _bomLineRepository.GetEffectiveAtAsync(productId, asOf, ct);

        List<CostCalculationLine> lines = bomLines
            .Select(bomLine => new CostCalculationLine(bomLine.ComponentId, bomLine.Component, bomLine.Quantity))
            .ToList();

        return await CalculateCoreAsync(productId, asOf, lines, ct);
    }

    /// <summary>
    /// Builds the breakdown of the single-figure basis. The buckets stay at zero rather than
    /// carrying the amount in <c>MaterialCost</c>: the figure is not a material cost, and filling a
    /// bucket with it would mislabel the split in the snapshot history and in the Finance cost fact.
    /// </summary>
    private static CostBreakdown BuildDirect(
        Guid productId,
        DateOnly asOf,
        ProductDirectCost directCost,
        IReadOnlyList<CostWarning> warnings)
    {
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

    /// <inheritdoc/>
    public async Task<CostBreakdown> CalculateForLinesAsync(
        Guid productId,
        DateOnly asOf,
        IReadOnlyList<CostCalculationLine> lines,
        CancellationToken ct)
    {
        return await CalculateCoreAsync(productId, asOf, lines, ct);
    }

    /// <summary>
    /// Prices any composition, whether it came from the database or from an unsaved draft.
    /// Labour is resolved from the product and the date alone, because an assembly output rate does
    /// not depend on which components are being assembled.
    /// </summary>
    private async Task<CostBreakdown> CalculateCoreAsync(
        Guid productId,
        DateOnly asOf,
        IReadOnlyList<CostCalculationLine> bomLines,
        CancellationToken ct)
    {
        List<CostWarning> warnings = new List<CostWarning>();

        // An empty input means the product had no composition at all on that date, which is
        // different from a composition whose positions could not be priced. Both give zero material
        // amounts, but only the first one hides every position from the user. Labour is not derived
        // from the composition, so it is still calculated below and reported on its own.
        if (bomLines.Count == 0)
        {
            warnings.Add(new CostWarning(
                CostWarningType.MissingBom,
                string.Format(CultureInfo.InvariantCulture, "Состав товара не определён на дату {0}.", asOf),
                null));
        }

        decimal materialCost = 0m;
        decimal logisticsCost = 0m;
        decimal packagingCost = 0m;

        List<CostLine> lines = new List<CostLine>(bomLines.Count);

        // One read for the whole composition instead of one per position: a composition of 25 lines
        // priced the naive way costs 25 round trips per calculation, and the editor recalculates on
        // every change and twice per preview.
        IReadOnlyDictionary<Guid, ComponentPrice> pricesByComponent = await _componentPriceRepository
            .GetEffectiveAtAsync(
                bomLines.Select(line => line.ComponentId).Distinct().ToList(),
                asOf,
                ct);

        foreach (CostCalculationLine bomLine in bomLines)
        {
            Component component = bomLine.Component;
            string componentName = component.Name;

            if (bomLine.Quantity <= 0m)
            {
                // Historical rows predate the Etap 1 validation. The amount is unusable, but it must
                // not take the whole product down: report it and keep the other positions.
                warnings.Add(new CostWarning(
                    CostWarningType.InvalidQuantity,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Некорректное количество компонента {0}: {1}.",
                        componentName,
                        bomLine.Quantity),
                    bomLine.ComponentId));
            }

            pricesByComponent.TryGetValue(bomLine.ComponentId, out ComponentPrice? componentPrice);

            if (componentPrice == null)
            {
                warnings.Add(new CostWarning(
                    CostWarningType.MissingComponentPrice,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Нет цены на компонент {0} на дату {1}.",
                        componentName,
                        asOf),
                    bomLine.ComponentId));
            }

            // A missing price yields a zero-priced line rather than an omitted one, so the user sees
            // that the position exists but was not counted.
            decimal pricePerUnit = 0m;
            decimal lineTotal = 0m;

            if (componentPrice != null && componentPrice.Quantity <= 0m)
            {
                // A price entered for zero units has no per-unit value, and dividing by it would
                // abort the whole calculation. Priced like a missing one: zero here, warning next to it.
                warnings.Add(new CostWarning(
                    CostWarningType.InvalidComponentPriceQuantity,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Некорректное количество в цене компонента {0}: {1}.",
                        componentName,
                        componentPrice.Quantity),
                    bomLine.ComponentId));
            }
            else if (componentPrice != null)
            {
                // The entered price covers componentPrice.Quantity units, so one unit costs
                // PricePerUnit / Quantity. The line multiplies first and divides last: 12 * 100 / 150
                // is exactly 8, while 12 * (100 / 150) carries the rounding of the division.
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
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Unknown component category {0}.",
                            component.Category));
            }
        }

        LaborResolution labor = await CalculateLaborCostAsync(productId, asOf, warnings, ct);

        return Build(productId, asOf, materialCost, logisticsCost, packagingCost, labor.Cost, lines, warnings, labor);
    }

    private static CostBreakdown Build(
        Guid productId,
        DateOnly asOf,
        decimal materialCost,
        decimal logisticsCost,
        decimal packagingCost,
        decimal laborCost,
        IReadOnlyList<CostLine> lines,
        IReadOnlyList<CostWarning> warnings,
        LaborResolution? labor = null)
    {
        // Labour is charged as one worker's full daily wage divided by the number of units that
        // worker assembles in a day, which is what ProductWorkRate.AssemblyRatePerDay expresses.
        return new CostBreakdown(
            productId,
            asOf,
            materialCost,
            logisticsCost,
            packagingCost,
            laborCost,
            materialCost + logisticsCost + packagingCost + laborCost,
            lines,
            warnings,
            ProductWorkRateId: labor?.ProductWorkRateId,
            WorkRateId: labor?.WorkRateId,
            WorkRateVersionId: labor?.WorkRateVersionId);
    }

    private async Task<LaborResolution> CalculateLaborCostAsync(
        Guid productId,
        DateOnly asOf,
        List<CostWarning> warnings,
        CancellationToken ct)
    {
        ProductWorkRate? productWorkRate = await _productWorkRateRepository
            .GetEffectiveAtAsync(productId, asOf, ct);

        if (productWorkRate == null)
        {
            warnings.Add(new CostWarning(
                CostWarningType.MissingWorkRate,
                string.Format(CultureInfo.InvariantCulture, "Норма выработки не задана на дату {0}.", asOf),
                null));

            return LaborResolution.Empty;
        }

        // The rate may have been physically removed, which soft-delete should prevent but the
        // calculation still has to survive.
        WorkRateVersion? version = await _workRateVersionRepository.GetEffectiveAtAsync(productWorkRate.WorkRateId, asOf, ct);

        if (version == null)
        {
            warnings.Add(new CostWarning(
                CostWarningType.MissingWorkRate,
                string.Format(CultureInfo.InvariantCulture, "Ставка работы не найдена на дату {0}.", asOf),
                null));

            return new LaborResolution(
                0m,
                productWorkRate.Id,
                productWorkRate.WorkRateId,
                null);
        }

        if (productWorkRate.AssemblyRatePerDay <= 0)
        {
            // Division by zero would abort the whole calculation and hide the material costs,
            // which are still valid and useful on their own.
            warnings.Add(new CostWarning(
                CostWarningType.InvalidQuantity,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Норма выработки равна нулю или отрицательна на дату {0}.",
                    asOf),
                null));

            return new LaborResolution(
                0m,
                productWorkRate.Id,
                productWorkRate.WorkRateId,
                version.Id);
        }

        return new LaborResolution(
            version.DailyWage / productWorkRate.AssemblyRatePerDay,
            productWorkRate.Id,
            productWorkRate.WorkRateId,
            version.Id);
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
