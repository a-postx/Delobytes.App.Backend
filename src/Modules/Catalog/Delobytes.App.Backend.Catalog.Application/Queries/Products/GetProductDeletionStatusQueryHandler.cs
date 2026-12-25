using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Stores;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Errors;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.Products;

public class GetProductDeletionStatusQuery : IRequest<GetProductDeletionStatusResponse>
{
    public Guid ProductId { get; set; }
}

public class GetProductDeletionStatusResponse
{
    public Guid ProductId { get; set; }

    public ProductStatus Status { get; set; }

    public DateTimeOffset? DeletionRequestedAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public string StatusMessage { get; set; } = string.Empty;
}

public class GetProductDeletionStatusQueryHandler : IRequestHandler<GetProductDeletionStatusQuery, GetProductDeletionStatusResponse>
{
    private readonly IProductReadStore _readStore;

    public GetProductDeletionStatusQueryHandler(IProductReadStore readStore)
    {
        _readStore = readStore;
    }

    public async Task<GetProductDeletionStatusResponse> Handle(GetProductDeletionStatusQuery request, CancellationToken cancellationToken)
    {
        // The client polls this endpoint every couple of seconds while a deletion is in flight, so it
        // reads the three lifecycle columns instead of the card graph the response never shows.
        ProductDeletionState? state = await _readStore.GetDeletionStateAsync(request.ProductId, cancellationToken);

        if (state == null)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        string statusMessage = state.Status switch
        {
            ProductStatus.DeletionPending => "Deletion in progress, checking for orders...",
            ProductStatus.Deleted => "Product deleted successfully.",
            ProductStatus.DeletionFailed => "Deletion failed: product has existing orders.",
            _ => "Product is active.",
        };

        return new GetProductDeletionStatusResponse
        {
            ProductId = state.ProductId,
            Status = state.Status,
            DeletionRequestedAt = state.DeletionRequestedAt,
            DeletedAt = state.DeletedAt,
            StatusMessage = statusMessage,
        };
    }
}
