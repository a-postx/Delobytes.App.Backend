using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.ProductCosts;

/// <summary>
/// Switches the product between the component cost basis and the single-figure basis in one
/// transaction. A two-request switch (close the composition, then enter the figure) would leave a
/// date on which the product has no cost at all, and every order that arrived in that window would
/// keep an incomplete zero-cost fact forever.
/// </summary>
public class SetProductCostBasisCommand : IRequest<SetProductCostBasisResponse>, IRequireRole
{
    public Guid ProductId { get; set; }

    public CostBasis Basis { get; set; }

    /// <summary>Full unit cost, required when <see cref="Basis"/> is direct cost.</summary>
    public decimal? DirectCostPerUnit { get; set; }

    /// <summary>
    /// Composition to switch to, required when <see cref="Basis"/> is the component basis and the
    /// product has no composition in force. Applying it in the same call is what keeps the switch
    /// gapless.
    /// </summary>
    public List<SetProductCostBasisItem>? Lines { get; set; }

    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };
}

public class SetProductCostBasisItem
{
    public Guid ComponentId { get; set; }

    public decimal Quantity { get; set; }
}

public class SetProductCostBasisResponse
{
    public Guid ProductId { get; set; }

    public CostBasis Basis { get; set; }

    public Guid? DirectCostId { get; set; }

    public DateOnly ValidFrom { get; set; }
}

public class SetProductCostBasisCommandHandler
    : IRequestHandler<SetProductCostBasisCommand, SetProductCostBasisResponse>
{
    private readonly IProductRepository _productRepository;
    private readonly IBomLineRepository _bomLineRepository;
    private readonly IComponentRepository _componentRepository;
    private readonly IProductDirectCostRepository _directCostRepository;
    private readonly IProductCostSnapshotService _snapshotService;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantTimeService _tenantTimeService;

    public SetProductCostBasisCommandHandler(
        IProductRepository productRepository,
        IBomLineRepository bomLineRepository,
        IComponentRepository componentRepository,
        IProductDirectCostRepository directCostRepository,
        IProductCostSnapshotService snapshotService,
        ITenantContext tenantContext,
        ITenantTimeService tenantTimeService)
    {
        _productRepository = productRepository;
        _bomLineRepository = bomLineRepository;
        _componentRepository = componentRepository;
        _directCostRepository = directCostRepository;
        _snapshotService = snapshotService;
        _tenantContext = tenantContext;
        _tenantTimeService = tenantTimeService;
    }

    public async Task<SetProductCostBasisResponse> Handle(
        SetProductCostBasisCommand request,
        CancellationToken cancellationToken)
    {
        Product? product = await _productRepository.GetByIdAsync(request.ProductId, cancellationToken);

        if (product == null)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        // ValidFrom of a new version is the tenant calendar date, not the UTC one: a switch made at
        // 01:00 in Samara belongs to the local working day, not to the previous UTC date.
        DateOnly today = await _tenantTimeService.GetTodayAsync(_tenantContext, cancellationToken);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        List<BomLine> openComposition = (await _bomLineRepository.GetOpenByProductIdAsync(product.Id, cancellationToken)).ToList();
        ProductDirectCost? openFigure = await _directCostRepository.GetOpenByProductIdAsync(product.Id, cancellationToken);

        // Captured before any mutation and under the old basis: the snapshot must describe what the
        // cost was before the change, not after it. The reason names what actually changed: a new
        // figure inside the figure basis is not a switch of the basis, and reporting it as one made
        // the history claim the user had switched sources twice.
        string triggerReason = ResolveSnapshotTrigger(request.Basis, openFigure);
        await _snapshotService.CaptureBeforeChangeAsync(new[] { product.Id }, triggerReason, cancellationToken);

        if (request.Basis == CostBasis.DirectCost)
        {
            if (request.DirectCostPerUnit == null)
            {
                throw new AppException(ErrorCodes.Common.ValidationFailed);
            }

            // The composition is closed, not removed: it stays reproducible for every earlier date
            // and remains available if the user switches back.
            foreach (BomLine line in openComposition)
            {
                line.CloseAt(today);
                line.UpdatedAt = now;
            }

            if (openFigure != null && openFigure.ValidFrom != today)
            {
                openFigure.CloseAt(today);
                openFigure.UpdatedAt = now;
            }

            Guid figureId = ApplyDirectCost(product.Id, openFigure, request.DirectCostPerUnit.Value, today, now);

            // One SaveChanges for both bases: the scope shares one CatalogDbContext, and splitting
            // it would let a failure leave the composition closed with no figure entered.
            await _directCostRepository.SaveChangesAsync(cancellationToken);

            return new SetProductCostBasisResponse
            {
                ProductId = product.Id,
                Basis = CostBasis.DirectCost,
                DirectCostId = figureId,
                ValidFrom = today,
            };
        }

        // Validated before anything is mutated: withdrawing the figure without leaving a composition
        // would move the product to "no cost at all", which the calculator reports as an incomplete
        // zero. Failing after the mutation would leave the entity graph half-changed for whichever
        // save path ran next.
        bool willHaveComposition = openComposition.Count > 0 || request.Lines is { Count: > 0 };

        if (!willHaveComposition)
        {
            throw new AppException(CatalogErrorCodes.ProductCostBasisBomRequired);
        }

        if (openFigure != null)
        {
            openFigure.CloseAt(today);
            openFigure.UpdatedAt = now;
        }

        if (request.Lines is { Count: > 0 })
        {
            await ReplaceCompositionAsync(product.Id, request.Lines, today, now, cancellationToken);
        }

        await _bomLineRepository.SaveChangesAsync(cancellationToken);

        return new SetProductCostBasisResponse
        {
            ProductId = product.Id,
            Basis = CostBasis.Components,
            DirectCostId = null,
            ValidFrom = today,
        };
    }

    /// <summary>
    /// Writes the figure version that starts today. A version that already started today is
    /// corrected in place: appending a second row for the same date would violate the unique index
    /// and make the effective-date lookup depend on the CreatedAt tie-break.
    /// </summary>
    private Guid ApplyDirectCost(
        Guid productId,
        ProductDirectCost? openFigure,
        decimal amountPerUnit,
        DateOnly today,
        DateTimeOffset now)
    {
        if (openFigure != null && openFigure.ValidFrom == today)
        {
            openFigure.AmountPerUnit = amountPerUnit;
            openFigure.UpdatedAt = now;

            return openFigure.Id;
        }

        ProductDirectCost cost = new ProductDirectCost
        {
            Id = EntityId.New(),
            ProductId = productId,
            AmountPerUnit = amountPerUnit,
            ValidFrom = today,
            CreatedAt = now,
        };

        _directCostRepository.Add(cost);

        return cost.Id;
    }

    /// <summary>
    /// Names what the request actually changes, so the history does not report a figure edit as a
    /// switch of the cost basis. A figure already in force means the basis stays and only its amount
    /// changes; without a figure the request moves the product between the two bases.
    /// </summary>
    /// <param name="targetBasis">Basis the request writes.</param>
    /// <param name="openFigure">Figure in force before the change, if any.</param>
    /// <returns>Snapshot trigger reason for the change.</returns>
    private static string ResolveSnapshotTrigger(CostBasis targetBasis, ProductDirectCost? openFigure)
    {
        if (targetBasis == CostBasis.DirectCost)
        {
            return openFigure == null ? "CostBasisChanged" : "DirectCostChanged";
        }

        // Writing a composition over an existing one is a composition change, not a basis switch.
        return openFigure == null ? "BomChanged" : "CostBasisChanged";
    }

    private async Task ReplaceCompositionAsync(
        Guid productId,
        List<SetProductCostBasisItem> items,
        DateOnly today,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (items.Any(item => item.Quantity <= 0m))
        {
            throw new AppException(CatalogErrorCodes.BomLineInvalidQuantity);
        }

        if (items.Select(item => item.ComponentId).Distinct().Count() != items.Count)
        {
            throw new AppException(ErrorCodes.Common.ValidationFailed);
        }

        foreach (SetProductCostBasisItem item in items)
        {
            if (await _componentRepository.GetByIdAsync(item.ComponentId, cancellationToken) == null)
            {
                throw new AppException(CatalogErrorCodes.BomComponentNotFound);
            }
        }

        // Mirrors UpsertProductBomCommandHandler. Closing twice is harmless: an already closed row
        // is not returned by GetOpenByProductIdAsync.
        IReadOnlyList<BomLine> open = await _bomLineRepository.GetOpenByProductIdAsync(productId, cancellationToken);

        foreach (BomLine line in open)
        {
            line.CloseAt(today);
            line.UpdatedAt = now;
        }

        foreach (SetProductCostBasisItem item in items)
        {
            _bomLineRepository.Add(new BomLine
            {
                Id = EntityId.New(),
                ProductId = productId,
                ComponentId = item.ComponentId,
                Quantity = item.Quantity,
                ValidFrom = today,
                CreatedAt = now,
            });
        }
    }
}
