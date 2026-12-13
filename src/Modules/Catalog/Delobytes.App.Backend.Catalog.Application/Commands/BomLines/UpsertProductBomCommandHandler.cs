using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.BomLines;

public class UpsertProductBomCommand : IRequest<UpsertProductBomResponse>, IRequireRole
{
    public Guid ProductId { get; set; }
    public List<UpsertProductBomItem> Lines { get; set; } = new List<UpsertProductBomItem>();
    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };
}

public class UpsertProductBomItem
{
    public Guid ComponentId { get; set; }
    public decimal Quantity { get; set; }
}

public class UpsertProductBomResponse
{
    public int Count { get; set; }
}

public class UpsertProductBomCommandHandler : IRequestHandler<UpsertProductBomCommand, UpsertProductBomResponse>
{
    private readonly IBomLineRepository _repository;
    private readonly IComponentRepository _componentRepository;
    private readonly IProductDirectCostRepository _directCostRepository;
    private readonly ITenantTimeService _tenantTimeService;

    public UpsertProductBomCommandHandler(
        IBomLineRepository repository,
        IComponentRepository componentRepository,
        IProductDirectCostRepository directCostRepository,
        ITenantTimeService tenantTimeService)
    {
        _repository = repository;
        _componentRepository = componentRepository;
        _directCostRepository = directCostRepository;
        _tenantTimeService = tenantTimeService;
    }

    public async Task<UpsertProductBomResponse> Handle(UpsertProductBomCommand request, CancellationToken cancellationToken)
    {
        if (request.Lines.Any(x => x.Quantity <= 0))
        {
            throw new AppException(CatalogErrorCodes.BomLineInvalidQuantity);
        }

        if (request.Lines.Select(x => x.ComponentId).Distinct().Count() != request.Lines.Count)
        {
            throw new AppException(ErrorCodes.Common.ValidationFailed);
        }

        // One round trip for the whole composition instead of one per line: a 150-line replace used
        // to hold the transaction open for 150 sequential reads.
        List<Guid> componentIds = request.Lines
            .Select(item => item.ComponentId)
            .Distinct()
            .ToList();

        IReadOnlyList<Component> components = await _componentRepository.GetByIdsAsync(componentIds, cancellationToken);

        Dictionary<Guid, Component> componentsById = components.ToDictionary(component => component.Id);

        foreach (UpsertProductBomItem item in request.Lines)
        {
            if (!componentsById.TryGetValue(item.ComponentId, out Component? component))
            {
                throw new AppException(CatalogErrorCodes.BomComponentNotFound);
            }

            // Mirrors CreateBomLineCommandHandler: a composition may only be built from components
            // that are present in the catalog, so an archived one cannot be slipped back in through
            // a bulk replace.
            if (!component.IsActive)
            {
                throw new AppException(CatalogErrorCodes.BomComponentArchived);
            }
        }

        // ValidFrom — календарная дата тенанта: UTC-дата на несколько часов отстаёт от
        // местной и сдвинула бы вступление состава в силу на предыдущий день.
        DateOnly today = await _tenantTimeService.GetTodayAsync(cancellationToken);

        // The two cost bases are alternatives, never a sum. The check runs before any mutation so a
        // rejected request leaves no trace of a change that never happened, and it reports the
        // switch endpoint instead of closing the figure on the caller's behalf.
        ProductDirectCost? directCost = await _directCostRepository.GetEffectiveAtAsync(request.ProductId, today, cancellationToken);

        if (directCost != null)
        {
            throw new AppException(CatalogErrorCodes.ProductCostBasisConflict);
        }

        IReadOnlyList<BomLine> open = await _repository.GetOpenByProductIdAsync(request.ProductId, cancellationToken);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        // The whole composition is replaced, so every open version ends today. Closing is dated
        // rather than flagged: a component dropped from the composition must stop being charged from
        // this date onwards, while staying in force for every earlier date. CloseAt keeps a version
        // that started today at an empty interval instead of an inverted one, and the effective-date
        // query then ignores it while the history keeps the row.
        foreach (BomLine line in open)
        {
            line.CloseAt(today);
            line.UpdatedAt = now;
        }

        foreach (UpsertProductBomItem item in request.Lines)
        {
            _repository.Add(new BomLine
            {
                Id = EntityId.New(),
                ProductId = request.ProductId,
                ComponentId = item.ComponentId,
                Quantity = item.Quantity,
                ValidFrom = today,
                CreatedAt = now
            });
        }

        await _repository.SaveChangesAsync(cancellationToken);

        return new UpsertProductBomResponse { Count = request.Lines.Count };
    }
}
