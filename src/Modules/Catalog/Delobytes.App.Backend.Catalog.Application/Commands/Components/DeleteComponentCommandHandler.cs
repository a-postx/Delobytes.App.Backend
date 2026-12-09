using System.Globalization;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.Components;

public class DeleteComponentCommand : IRequest<DeleteComponentResponse>, IRequireRole
{
    public Guid Id { get; set; }

    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };
}

public class DeleteComponentResponse
{
}

public class DeleteComponentCommandHandler : IRequestHandler<DeleteComponentCommand, DeleteComponentResponse>
{
    private const int NamedProductLimit = 5;

    private readonly IComponentRepository _repository;
    private readonly IComponentPriceRepository _priceRepository;
    private readonly IBomLineRepository _bomLineRepository;

    public DeleteComponentCommandHandler(
        IComponentRepository repository,
        IComponentPriceRepository priceRepository,
        IBomLineRepository bomLineRepository)
    {
        _repository = repository;
        _priceRepository = priceRepository;
        _bomLineRepository = bomLineRepository;
    }

    public async Task<DeleteComponentResponse> Handle(DeleteComponentCommand request, CancellationToken cancellationToken)
    {
        Component? component = await _repository.GetByIdAsync(request.Id, cancellationToken);

        if (component == null)
        {
            throw new AppException(CatalogErrorCodes.ComponentNotFound);
        }

        // Refused rather than cascaded: archiving a component that a product still consumes would
        // leave the product pricing something the user can no longer see in the catalog. Closing the
        // composition is a dated change to the product, so the user has to make it explicitly.
        // Versions closed earlier are history and do not block the deletion, and a repeated delete of
        // an already archived component stays a no-op regardless of its composition.
        if (component.IsActive)
        {
            IReadOnlyList<ComponentUsage> usage = await _bomLineRepository
                .GetOpenUsageByComponentIdAsync(component.Id, cancellationToken);

            if (usage.Count > 0)
            {
                throw new AppException(CatalogErrorCodes.ComponentInUse, BuildInUseMessage(usage));
            }
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;

        // Soft delete — mark as inactive
        component.IsActive = false;

        // Deactivate the current price version so the component drops out of cost calculations.
        // ValidFrom stays untouched, so the archived history keeps its ordering.
        ComponentPrice? activePrice = await _priceRepository.GetActiveByComponentIdAsync(component.Id, cancellationToken);
        if (activePrice != null)
        {
            activePrice.IsActive = false;
            activePrice.UpdatedAt = now;
        }

        await _repository.SaveChangesAsync(cancellationToken);

        return new DeleteComponentResponse();
    }

    private static string BuildInUseMessage(IReadOnlyList<ComponentUsage> usage)
    {
        string listed = string.Join(
            ", ",
            usage.Take(NamedProductLimit).Select(entry => string.Concat("«", entry.ProductName, "»")));

        if (usage.Count > NamedProductLimit)
        {
            listed = string.Format(CultureInfo.InvariantCulture, "{0} и другие — всего {1}", listed, usage.Count);
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            "Компонент входит в состав товаров: {0}. Уберите его из состава и повторите удаление.",
            listed);
    }
}
