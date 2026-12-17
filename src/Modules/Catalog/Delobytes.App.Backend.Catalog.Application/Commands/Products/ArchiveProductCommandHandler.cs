using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Commands.Products;

public class ArchiveProductCommand : IRequest<ArchiveProductResponse>, IRequireRole
{
    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Manager, Role.Administrator };

    public Guid ProductId { get; set; }
}

public class ArchiveProductResponse
{
}

public class ArchiveProductCommandHandler : IRequestHandler<ArchiveProductCommand, ArchiveProductResponse>
{
    private readonly IProductRepository _repository;
    private readonly TimeProvider _timeProvider;

    public ArchiveProductCommandHandler(IProductRepository repository, TimeProvider timeProvider)
    {
        _repository = repository;
        _timeProvider = timeProvider;
    }

    public async Task<ArchiveProductResponse> Handle(ArchiveProductCommand request, CancellationToken cancellationToken)
    {
        Product? product = await _repository.GetWithChannelProductsByIdAsync(request.ProductId, cancellationToken);

        if (product == null || product.Status == ProductStatus.Deleted)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        // The decision is recorded on the product only. ChannelProduct.IsActive reports whether the
        // card is still listed in the channel, which archiving does not change, and the import sets
        // it back to true on the next sync regardless -- writing it here only produced a flag that
        // flipped twice per day and stated nothing about the actual channel listing.
        //
        // A repeated archive changes nothing: ArchivedAt records when the product actually left the
        // active catalogue and must keep its first value.
        product.TryArchive(_timeProvider.GetUtcNow());

        await _repository.SaveChangesAsync(cancellationToken);

        return new ArchiveProductResponse();
    }
}
