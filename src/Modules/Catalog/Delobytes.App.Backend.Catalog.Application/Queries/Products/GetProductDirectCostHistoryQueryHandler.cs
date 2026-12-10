using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.Products;

/// <summary>
/// Requests the version history of the single-figure product cost, so the client can draw the
/// entered figure as a step chart without reading the calculated cost snapshots.
/// </summary>
public class GetProductDirectCostHistoryQuery : IRequest<GetProductDirectCostHistoryResponse>
{
    /// <summary>Gets or sets the product whose figure versions are requested.</summary>
    public Guid ProductId { get; set; }
}

public class GetProductDirectCostHistoryResponse
{
    /// <summary>Gets or sets the versions, newest first.</summary>
    public List<ProductDirectCostVersionDto> Items { get; set; } = new List<ProductDirectCostVersionDto>();
}

public class ProductDirectCostVersionDto
{
    /// <summary>Gets or sets the version identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the full unit cost entered by the user.</summary>
    public decimal AmountPerUnit { get; set; }

    /// <summary>Gets or sets the first date on which this figure applied.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>
    /// Gets or sets the first date on which this figure no longer applied; null while it is still
    /// in force, which is what makes the last point of the chart open-ended.
    /// </summary>
    public DateOnly? ValidTo { get; set; }

    /// <summary>Gets or sets the creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the last correction timestamp.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }
}

public class GetProductDirectCostHistoryQueryHandler
    : IRequestHandler<GetProductDirectCostHistoryQuery, GetProductDirectCostHistoryResponse>
{
    private readonly IProductRepository _productRepository;
    private readonly IProductDirectCostRepository _directCostRepository;

    public GetProductDirectCostHistoryQueryHandler(
        IProductRepository productRepository,
        IProductDirectCostRepository directCostRepository)
    {
        _productRepository = productRepository;
        _directCostRepository = directCostRepository;
    }

    public async Task<GetProductDirectCostHistoryResponse> Handle(
        GetProductDirectCostHistoryQuery request,
        CancellationToken cancellationToken)
    {
        bool productExists = await _productRepository.ExistsAsync(request.ProductId, cancellationToken);

        if (!productExists)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        IReadOnlyList<ProductDirectCost> versions = await _directCostRepository
            .GetHistoryByProductIdAsync(request.ProductId, cancellationToken);

        return new GetProductDirectCostHistoryResponse
        {
            Items = versions
                .Select(version => new ProductDirectCostVersionDto
                {
                    Id = version.Id,
                    AmountPerUnit = version.AmountPerUnit,
                    ValidFrom = version.ValidFrom,
                    ValidTo = version.ValidTo,
                    CreatedAt = version.CreatedAt,
                    UpdatedAt = version.UpdatedAt,
                })
                .ToList(),
        };
    }
}
