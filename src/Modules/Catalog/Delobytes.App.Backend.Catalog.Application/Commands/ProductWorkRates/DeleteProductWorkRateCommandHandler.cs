using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.ProductWorkRates;

public class DeleteProductWorkRateCommand : IRequest<DeleteProductWorkRateResponse>, IRequireRole
{
    public Guid Id { get; set; }

    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };
}

public class DeleteProductWorkRateResponse
{
}

public class DeleteProductWorkRateCommandHandler : IRequestHandler<DeleteProductWorkRateCommand, DeleteProductWorkRateResponse>
{
    private readonly IProductWorkRateRepository _repository;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantTimeService _tenantTimeService;

    public DeleteProductWorkRateCommandHandler(
        IProductWorkRateRepository repository,
        ITenantContext tenantContext,
        ITenantTimeService tenantTimeService)
    {
        _repository = repository;
        _tenantContext = tenantContext;
        _tenantTimeService = tenantTimeService;
    }

    public async Task<DeleteProductWorkRateResponse> Handle(DeleteProductWorkRateCommand request, CancellationToken cancellationToken)
    {
        ProductWorkRate? rate = await _repository.GetByIdAsync(request.Id, cancellationToken);

        if (rate == null)
        {
            throw new AppException(CatalogErrorCodes.ProductWorkRateNotFound);
        }

        // Idempotent: a second submit must not move RemovedFrom forward, which would extend the
        // period during which the version is still charged. A response, not an exception -- the
        // end state the caller asked for is the one already in place.
        if (rate.Status == ProductWorkRateStatus.Removed)
        {
            return new DeleteProductWorkRateResponse();
        }

        DateOnly today = await _tenantTimeService.GetTodayAsync(_tenantContext, cancellationToken);

        // A version can only stop being in force on a date on which it had already started: removing
        // a future-dated version on its own start date would claim it was never in force, while
        // setting the date to "today" for such a version would resolve it as effective for a span
        // that ends before it begins.
        DateOnly removedFrom = today > rate.ValidFrom ? today : rate.ValidFrom.AddDays(1);

        rate.Status = ProductWorkRateStatus.Removed;
        rate.RemovedFrom = removedFrom;
        rate.UpdatedAt = DateTimeOffset.UtcNow;

        await _repository.SaveChangesAsync(cancellationToken);

        return new DeleteProductWorkRateResponse();
    }
}
