using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.Products;

public class GetProductCostPeriodsQuery : IRequest<GetProductCostPeriodsResponse>
{
    public Guid ProductId { get; set; }
}

public class GetProductCostPeriodsResponse
{
    public List<ProductCostPeriodDto> Items { get; set; } = new List<ProductCostPeriodDto>();
}

/// <summary>
/// One stretch of time during which the product cost the same amount. Amounts are recalculated from
/// the input versions, so the list answers "how the current cost was reached" and not "what the
/// system wrote down before an edit".
/// </summary>
public class ProductCostPeriodDto
{
    public DateOnly ValidFrom { get; set; }

    /// <summary>First date the cost no longer applied; null for the period still in force.</summary>
    public DateOnly? ValidTo { get; set; }

    public decimal TotalCost { get; set; }

    public CostBasis Basis { get; set; }

    public bool IsComplete { get; set; }
}

/// <summary>
/// Builds the cost history as periods of constant cost by recalculating the calculation on every
/// date an input changed.
/// </summary>
public class GetProductCostPeriodsQueryHandler
    : IRequestHandler<GetProductCostPeriodsQuery, GetProductCostPeriodsResponse>
{
    /// <summary>
    /// Upper bound on recalculated dates. A long history with frequently corrected prices would
    /// otherwise turn one dialog request into hundreds of calculations; the oldest dates are dropped
    /// first, because the dialog is about how the current cost was reached.
    /// </summary>
    private const int MaxCandidateDates = 200;

    private readonly IProductRepository _productRepository;
    private readonly IProductDirectCostRepository _directCostRepository;
    private readonly IBomLineRepository _bomLineRepository;
    private readonly IProductWorkRateRepository _productWorkRateRepository;
    private readonly IProductCostSnapshotRepository _snapshotRepository;
    private readonly ICostCalculator _costCalculator;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantTimeService _tenantTimeService;

    public GetProductCostPeriodsQueryHandler(
        IProductRepository productRepository,
        IProductDirectCostRepository directCostRepository,
        IBomLineRepository bomLineRepository,
        IProductWorkRateRepository productWorkRateRepository,
        IProductCostSnapshotRepository snapshotRepository,
        ICostCalculator costCalculator,
        ITenantContext tenantContext,
        ITenantTimeService tenantTimeService)
    {
        _productRepository = productRepository;
        _directCostRepository = directCostRepository;
        _bomLineRepository = bomLineRepository;
        _productWorkRateRepository = productWorkRateRepository;
        _snapshotRepository = snapshotRepository;
        _costCalculator = costCalculator;
        _tenantContext = tenantContext;
        _tenantTimeService = tenantTimeService;
    }

    public async Task<GetProductCostPeriodsResponse> Handle(
        GetProductCostPeriodsQuery request,
        CancellationToken cancellationToken)
    {
        Product? product = await _productRepository.GetByIdAsync(request.ProductId, cancellationToken);

        if (product == null)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        DateOnly today = await _tenantTimeService.GetTodayAsync(_tenantContext, cancellationToken);
        List<DateOnly> dates = await CollectChangeDatesAsync(product.Id, today, cancellationToken);

        List<CostBreakdown> breakdowns = new List<CostBreakdown>(dates.Count);
        foreach (DateOnly date in dates)
        {
            breakdowns.Add(await _costCalculator.CalculateAsync(product.Id, date, cancellationToken));
        }

        return new GetProductCostPeriodsResponse
        {
            Items = CostPeriodBuilder.Build(breakdowns)
                .Select(period => new ProductCostPeriodDto
                {
                    ValidFrom = period.ValidFrom,
                    ValidTo = period.ValidTo,
                    TotalCost = period.TotalCost,
                    Basis = period.Basis,
                    IsComplete = period.IsComplete,
                })
                .ToList(),
        };
    }

    /// <summary>
    /// Collects the dates on which the cost could have changed: every version start of the inputs
    /// plus the dates already on record as change days. Snapshot days are needed because some inputs
    /// are corrected in place and keep their version start date.
    /// </summary>
    private async Task<List<DateOnly>> CollectChangeDatesAsync(
        Guid productId,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        HashSet<DateOnly> dates = new HashSet<DateOnly> { today };

        foreach (ProductDirectCost version in await _directCostRepository.GetHistoryByProductIdAsync(productId, cancellationToken))
        {
            dates.Add(version.ValidFrom);
        }

        foreach (BomLine line in await _bomLineRepository.GetHistoryByProductIdAsync(productId, cancellationToken))
        {
            dates.Add(line.ValidFrom);
        }

        foreach (ProductWorkRate rateVersion in await _productWorkRateRepository.GetByProductIdAsync(productId, cancellationToken))
        {
            dates.Add(rateVersion.ValidFrom);
        }

        (int _, IReadOnlyList<ProductCostSnapshot> snapshots) = await _snapshotRepository
            .GetHistoryAsync(productId, 0, MaxCandidateDates, cancellationToken);

        foreach (ProductCostSnapshot snapshot in snapshots)
        {
            dates.Add(snapshot.AsOfDate);
        }

        List<DateOnly> ordered = dates
            .Where(date => date <= today)
            .OrderBy(date => date)
            .ToList();

        return ordered.Count > MaxCandidateDates
            ? ordered.Skip(ordered.Count - MaxCandidateDates).ToList()
            : ordered;
    }
}
