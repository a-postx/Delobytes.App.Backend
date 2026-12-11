using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.ProductWorkRates;

/// <summary>
/// Returns every rate version of one product, newest first: the version history of the product.
/// </summary>
public class GetProductWorkRatesByProductQuery : IRequest<GetProductWorkRatesByProductResponse>
{
    public Guid ProductId { get; set; }
}

public class GetProductWorkRatesByProductResponse
{
    public List<ProductWorkRateDto> Items { get; init; } = [];
}

public class GetProductWorkRatesByProductQueryHandler
    : IRequestHandler<GetProductWorkRatesByProductQuery, GetProductWorkRatesByProductResponse>
{
    private readonly IProductWorkRateRepository _repository;
    private readonly IWorkRateVersionRepository _versionRepository;

    public GetProductWorkRatesByProductQueryHandler(
        IProductWorkRateRepository repository,
        IWorkRateVersionRepository versionRepository)
    {
        _repository = repository;
        _versionRepository = versionRepository;
    }

    public async Task<GetProductWorkRatesByProductResponse> Handle(
        GetProductWorkRatesByProductQuery request,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ProductWorkRate> rates = await _repository.GetByProductIdAsync(
            request.ProductId,
            cancellationToken);

        // Resolved once for the whole history, never per version: every row of one product may
        // still point at a different rate.
        IReadOnlyDictionary<Guid, WorkRateVersion> activeVersionsByWorkRateId = await _versionRepository
            .GetActiveByWorkRateIdsAsync(
                rates.Select(r => r.WorkRateId).Distinct().ToList(),
                cancellationToken);

        return new GetProductWorkRatesByProductResponse
        {
            Items = rates
                .Select(r =>
                {
                    activeVersionsByWorkRateId.TryGetValue(r.WorkRateId, out WorkRateVersion? version);

                    return ProductWorkRateDtoMapper.Map(r, version);
                })
                .ToList(),
        };
    }
}
