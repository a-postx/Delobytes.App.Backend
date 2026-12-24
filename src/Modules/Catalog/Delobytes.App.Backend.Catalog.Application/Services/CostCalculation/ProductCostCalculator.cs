using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Calculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;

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
            // resolve: charging the figure and the composition at once would double the cost.
            bool compositionInForce = await _bomLineRepository.ExistsEffectiveAtAsync(productId, asOf, ct);

            return ProductCostAggregator.CalculateDirect(productId, asOf, directCost, compositionInForce);
        }

        IReadOnlyList<BomLine> bomLines = await _bomLineRepository.GetEffectiveAtAsync(productId, asOf, ct);

        List<CostCalculationLine> lines = bomLines
            .Select(bomLine => new CostCalculationLine(bomLine.ComponentId, bomLine.Component, bomLine.Quantity))
            .ToList();

        return await CalculateCoreAsync(productId, asOf, lines, ct);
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
    /// Loads the prices and labour inputs for a composition and hands them to the pure domain
    /// calculation. Labour is resolved from the product and the date alone, because an assembly
    /// output rate does not depend on which components are being assembled.
    /// </summary>
    private async Task<CostBreakdown> CalculateCoreAsync(
        Guid productId,
        DateOnly asOf,
        IReadOnlyList<CostCalculationLine> bomLines,
        CancellationToken ct)
    {
        // One read for the whole composition instead of one per position.
        IReadOnlyDictionary<Guid, ComponentPrice> pricesByComponent = await _componentPriceRepository
            .GetEffectiveAtAsync(
                bomLines.Select(line => line.ComponentId).Distinct().ToList(),
                asOf,
                ct)
            ?? new Dictionary<Guid, ComponentPrice>();

        ProductWorkRate? productWorkRate = await _productWorkRateRepository
            .GetEffectiveAtAsync(productId, asOf, ct);

        WorkRateVersion? workRateVersion = null;

        if (productWorkRate != null)
        {
            workRateVersion = await _workRateVersionRepository
                .GetEffectiveAtAsync(productWorkRate.WorkRateId, asOf, ct);
        }

        return ProductCostAggregator.CalculateComponents(
            productId,
            asOf,
            bomLines,
            pricesByComponent,
            productWorkRate,
            workRateVersion);
    }
}
