using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.ProductCosts;

/// <summary>
/// Withdraws the single-figure cost from today onwards. The version is dated closed rather than
/// deleted, so every earlier date keeps resolving to the figure the user actually entered.
/// </summary>
public class DeleteProductDirectCostCommand : IRequest<DeleteProductDirectCostResponse>, IRequireRole
{
    public Guid Id { get; set; }

    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };
}

public class DeleteProductDirectCostResponse
{
}

public class DeleteProductDirectCostCommandHandler
    : IRequestHandler<DeleteProductDirectCostCommand, DeleteProductDirectCostResponse>
{
    private readonly IProductDirectCostRepository _repository;
    private readonly IProductCostSnapshotService _snapshotService;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantTimeService _tenantTimeService;

    public DeleteProductDirectCostCommandHandler(
        IProductDirectCostRepository repository,
        IProductCostSnapshotService snapshotService,
        ITenantContext tenantContext,
        ITenantTimeService tenantTimeService)
    {
        _repository = repository;
        _snapshotService = snapshotService;
        _tenantContext = tenantContext;
        _tenantTimeService = tenantTimeService;
    }

    public async Task<DeleteProductDirectCostResponse> Handle(
        DeleteProductDirectCostCommand request,
        CancellationToken cancellationToken)
    {
        ProductDirectCost? cost = await _repository.GetByIdAsync(request.Id, cancellationToken);

        if (cost == null)
        {
            throw new AppException(CatalogErrorCodes.ProductDirectCostNotFound);
        }

        DateOnly today = await _tenantTimeService.GetTodayAsync(_tenantContext, cancellationToken);

        // Idempotent: a second submit must not move ValidTo forward, which would extend the period
        // during which the figure still applies. The end state the caller asked for already holds.
        if (cost.ValidTo != null && cost.ValidTo <= today)
        {
            return new DeleteProductDirectCostResponse();
        }

        await _snapshotService.CaptureBeforeChangeAsync(new[] { cost.ProductId }, "DirectCostRemoved", cancellationToken);

        // A version withdrawn on the day it was meant to start gets an empty interval instead of an
        // inverted one, exactly as BomLine and ProductWorkRate do.
        cost.CloseAt(today);
        cost.UpdatedAt = DateTimeOffset.UtcNow;

        await _repository.SaveChangesAsync(cancellationToken);

        return new DeleteProductDirectCostResponse();
    }
}
