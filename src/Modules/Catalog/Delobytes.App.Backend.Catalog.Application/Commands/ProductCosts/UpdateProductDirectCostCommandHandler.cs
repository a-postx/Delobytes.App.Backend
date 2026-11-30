using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.ProductCosts;

/// <summary>
/// Corrects the version of the single-figure cost that is in force today, as opposed to
/// <see cref="SetProductCostBasisCommand"/>, which writes a new version and starts a new period.
/// </summary>
public class UpdateProductDirectCostCommand : IRequest<UpdateProductDirectCostResponse>, IRequireRole
{
    public Guid Id { get; set; }

    public decimal AmountPerUnit { get; set; }

    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };
}

public class UpdateProductDirectCostResponse
{
}

public class UpdateProductDirectCostCommandHandler
    : IRequestHandler<UpdateProductDirectCostCommand, UpdateProductDirectCostResponse>
{
    private readonly IProductDirectCostRepository _repository;
    private readonly IProductCostSnapshotService _snapshotService;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantTimeService _tenantTimeService;

    public UpdateProductDirectCostCommandHandler(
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

    public async Task<UpdateProductDirectCostResponse> Handle(
        UpdateProductDirectCostCommand request,
        CancellationToken cancellationToken)
    {
        ProductDirectCost? cost = await _repository.GetByIdAsync(request.Id, cancellationToken);

        if (cost == null)
        {
            throw new AppException(CatalogErrorCodes.ProductDirectCostNotFound);
        }

        DateOnly today = await _tenantTimeService.GetTodayAsync(_tenantContext, cancellationToken);

        // Editing a closed version would never change a calculation: it is not the effective one for
        // any date from its ValidTo onwards, and its earlier dates are already reported on.
        if (!cost.IsEffectiveAt(today))
        {
            throw new AppException(CatalogErrorCodes.ProductDirectCostNotFound);
        }

        await _snapshotService.CaptureBeforeChangeAsync(new[] { cost.ProductId }, "DirectCostChanged", cancellationToken);

        // In place, not a new version: the user is correcting today's figure, not asserting that it
        // was different yesterday. A genuine change of figure is a new version via the basis switch.
        cost.AmountPerUnit = request.AmountPerUnit;
        cost.UpdatedAt = DateTimeOffset.UtcNow;

        await _repository.SaveChangesAsync(cancellationToken);

        return new UpdateProductDirectCostResponse();
    }
}
