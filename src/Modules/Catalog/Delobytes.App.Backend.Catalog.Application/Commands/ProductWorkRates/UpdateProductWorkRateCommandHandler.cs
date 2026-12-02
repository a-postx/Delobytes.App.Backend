using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.ProductWorkRates;

/// <summary>
/// Corrects a work rate version that has not started yet — the path for an obvious typo entered for
/// today or a future date. A version that already started is never corrected in place: the interval
/// it covers has been used by cost calculations, so fixing it there would rewrite closed history and
/// requires a new version instead.
/// </summary>
public class UpdateProductWorkRateCommand : IRequest<UpdateProductWorkRateResponse>, IRequireRole
{
    public Guid Id { get; set; }

    public Guid WorkRateId { get; set; }

    public int AssemblyRatePerDay { get; set; }

    public DateOnly ValidFrom { get; set; }

    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };
}

public class UpdateProductWorkRateResponse
{
}

public class UpdateProductWorkRateCommandHandler : IRequestHandler<UpdateProductWorkRateCommand, UpdateProductWorkRateResponse>
{
    private readonly IProductWorkRateRepository _repository;
    private readonly IWorkRateRepository _workRateRepository;
    private readonly ITenantContext _tenantContext;
    private readonly ITenantTimeService _tenantTimeService;

    public UpdateProductWorkRateCommandHandler(
        IProductWorkRateRepository repository,
        IWorkRateRepository workRateRepository,
        ITenantContext tenantContext,
        ITenantTimeService tenantTimeService)
    {
        _repository = repository;
        _workRateRepository = workRateRepository;
        _tenantContext = tenantContext;
        _tenantTimeService = tenantTimeService;
    }

    public async Task<UpdateProductWorkRateResponse> Handle(UpdateProductWorkRateCommand request, CancellationToken cancellationToken)
    {
        ProductWorkRate? rate = await _repository.GetByIdAsync(request.Id, cancellationToken);

        if (rate == null)
        {
            throw new AppException(CatalogErrorCodes.ProductWorkRateNotFound);
        }

        // Editing a superseded or removed version would never change a calculation: it is not the
        // effective one for any date going forward. Allowing the edit would reintroduce the
        // "silently does nothing" behaviour this task removes. RemovedFrom is deliberately not
        // touched here: an active version has none, and a removed one cannot be reached.
        if (rate.Status != ProductWorkRateStatus.Active)
        {
            throw new AppException(CatalogErrorCodes.ProductWorkRateNotFound);
        }

        // A version that already started has been charged to at least one date: a sale imported for
        // that day resolved its cost against this rate. Correcting it in place would silently change
        // figures already reported, so the only correct path is a new version from the wanted date.
        // The boundary is the tenant's local day, not UTC: cost resolution uses the same date.
        DateOnly today = await _tenantTimeService.GetTodayAsync(_tenantContext, cancellationToken);

        if (rate.ValidFrom < today)
        {
            throw new AppException(CatalogErrorCodes.ProductWorkRateCorrectionNotAllowed);
        }

        // Moving the start date backwards would have the same effect as correcting an old version:
        // the version would begin covering days it never covered. Creating a version for a past date
        // stays available through POST, where the user states a new version rather than a fix.
        if (request.ValidFrom < today)
        {
            throw new AppException(CatalogErrorCodes.ProductWorkRateValidFromInPast);
        }

        if (request.WorkRateId != rate.WorkRateId)
        {
            WorkRate? workRate = await _workRateRepository.GetByIdAsync(request.WorkRateId, cancellationToken) ?? throw new AppException(CatalogErrorCodes.WorkRateNotFound);
        }

        List<ProductWorkRate> otherVersions = (await _repository.GetByProductIdAsync(rate.ProductId, cancellationToken))
            .Where(v => v.Id != rate.Id)
            .ToList();

        // No two versions of the same product may share a ValidFrom: the tie-break in
        // GetEffectiveAtAsync (ThenByDescending(CreatedAt)) would otherwise resolve a duplicate
        // unpredictably.
        if (otherVersions.Any(v => v.ValidFrom == request.ValidFrom))
        {
            throw new AppException(CatalogErrorCodes.ProductWorkRateValidFromConflict);
        }

        // The edited version must remain the latest one for the product; otherwise an older
        // version would win the effective-date resolution and the correction the user just made
        // would not take effect.
        if (otherVersions.Any(v => v.ValidFrom > request.ValidFrom))
        {
            throw new AppException(CatalogErrorCodes.ProductWorkRateValidFromNotLatest);
        }

        rate.WorkRateId = request.WorkRateId;
        rate.AssemblyRatePerDay = request.AssemblyRatePerDay;
        rate.ValidFrom = request.ValidFrom;

        await _repository.SaveChangesAsync(cancellationToken);

        return new UpdateProductWorkRateResponse();
    }
}
