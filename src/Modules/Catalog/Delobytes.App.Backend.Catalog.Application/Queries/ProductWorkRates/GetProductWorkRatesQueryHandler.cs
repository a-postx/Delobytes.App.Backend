using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.ProductWorkRates;

/// <summary>
/// Returns the product work rate list: one page of products with every version of each of them.
/// </summary>
/// <remarks>
/// Paging counts products, not versions: a product with several versions is never split across a
/// page boundary, otherwise a group would break apart and the archived-version counter would lie.
/// <see cref="GetProductWorkRatesResponse.TotalCount"/> is therefore the number of matching
/// products, not the number of rows returned.
/// Pagination is mandatory: an omitted <see cref="Page"/> means the first page, and no request
/// returns every product without <c>Skip</c>/<c>Take</c>.
/// </remarks>
public class GetProductWorkRatesQuery : IRequest<GetProductWorkRatesResponse>
{
    /// <summary>
    /// Optional free-text filter over the product name and SKU: case-insensitive substring match,
    /// a product is kept when either field contains the term. Blank or whitespace-only values mean
    /// "no search". The value is trimmed and capped at 200 characters.
    /// </summary>
    public string? Search { get; set; }

    /// <summary>
    /// Optional exact product filter: a deep link from a product cost card stays on that product
    /// instead of matching every SKU containing its text. Null means every product.
    /// </summary>
    public Guid? ProductId { get; set; }

    /// <summary>
    /// Group-level status filter. Note that the source is the ProductWorkRates table, so
    /// <see cref="ProductWorkRateGroupFilter.All"/> means "every product that has at least one
    /// version", not "every product in the catalog": a product without any rate version has no
    /// rows here and cannot be returned by this endpoint.
    /// </summary>
    public ProductWorkRateGroupFilter Status { get; set; } = ProductWorkRateGroupFilter.Active;

    /// <summary>
    /// 1-based page number. Omitted means page 1; values below 1 are treated as page 1.
    /// Pagination is always applied, so no value of this property returns every product.
    /// </summary>
    public int? Page { get; set; }

    /// <summary>
    /// Number of products per page, clamped to 1..200. Applied on every request; omitted means
    /// the default of 25.
    /// </summary>
    public int? PageSize { get; set; }

    /// <summary>
    /// Sort key, resolved against a whitelist: productName (default), updatedAt, validFrom.
    /// Unknown or missing values fall back to productName. The date keys describe the latest
    /// version of each product.
    /// </summary>
    public string? SortBy { get; set; }

    /// <summary>
    /// Sort direction: "asc" (default) or "desc". Any other value falls back to ascending.
    /// </summary>
    public string? SortDir { get; set; }

    /// <summary>
    /// When true, <see cref="GetProductWorkRatesResponse.StatusCounts"/> is populated with
    /// per-group totals computed over the whole filtered set, so the filter labels stay correct
    /// while the list itself is paged.
    /// </summary>
    public bool IncludeCounts { get; set; }
}

public class GetProductWorkRatesResponse
{
    /// <summary>
    /// Rate versions of the products on the requested page. A page carries every version of each
    /// product that fell on it, so this list is longer than <see cref="TotalCount"/> whenever some
    /// product has more than one version.
    /// </summary>
    public List<ProductWorkRateDto> Items { get; init; } = [];

    /// <summary>
    /// Number of distinct products matching the filter, not the number of rows in
    /// <see cref="Items"/>: a page carries every version of each of its products.
    /// </summary>
    public int TotalCount { get; init; }

    /// <summary>Page that was served, 1-based.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Page size that was applied, after clamping.</summary>
    public int PageSize { get; init; }

    /// <summary>Present only when the request asked for counts. Counted per product, not per version.</summary>
    public ProductWorkRateGroupCounts? StatusCounts { get; init; }
}

/// <summary>
/// Group-level totals: each counter is the number of products matching that filter, counted the
/// same way as the list itself, so a product with an active and an inactive version counts once
/// in <see cref="Active"/> and once in <see cref="Inactive"/>.
/// </summary>
public class ProductWorkRateGroupCounts
{
    /// <summary>Products with at least one active version.</summary>
    public int Active { get; init; }

    /// <summary>Products with at least one inactive version.</summary>
    public int Inactive { get; init; }

    /// <summary>
    /// Products with at least one version of any status. Products that have no rate version at all
    /// are not counted: the query reads the ProductWorkRates table.
    /// </summary>
    public int All { get; init; }
}

public class GetProductWorkRatesQueryHandler : IRequestHandler<GetProductWorkRatesQuery, GetProductWorkRatesResponse>
{
    private const int DefaultPageSize = 25;
    private const int MinPageSize = 1;
    private const int MaxPageSize = 200;

    private readonly IProductWorkRateRepository _repository;
    private readonly IWorkRateVersionRepository _versionRepository;

    public GetProductWorkRatesQueryHandler(
        IProductWorkRateRepository repository,
        IWorkRateVersionRepository versionRepository)
    {
        _repository = repository;
        _versionRepository = versionRepository;
    }

    public async Task<GetProductWorkRatesResponse> Handle(
        GetProductWorkRatesQuery request,
        CancellationToken cancellationToken)
    {
        // Paging is unconditional: an omitted page means the first page, never every product.
        int page = Math.Max(request.Page ?? 1, 1);
        int pageSize = Math.Clamp(request.PageSize ?? DefaultPageSize, MinPageSize, MaxPageSize);
        int skipProducts = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        int takeProducts = pageSize;

        bool descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);

        (int totalCount, IReadOnlyList<ProductWorkRate> rates) = await _repository.GetPagedByProductAsync(
            request.Status,
            request.Search,
            request.ProductId,
            skipProducts,
            takeProducts,
            request.SortBy,
            descending,
            cancellationToken);

        // The rate name comes with the row (the repository includes WorkRate); the wage of the
        // currently active rate version is resolved once for the whole page, never per row.
        IReadOnlyDictionary<Guid, WorkRateVersion> activeVersionsByWorkRateId = await _versionRepository
            .GetActiveByWorkRateIdsAsync(
                rates.Select(r => r.WorkRateId).Distinct().ToList(),
                cancellationToken);

        ProductWorkRateGroupCounts? statusCounts = null;

        if (request.IncludeCounts)
        {
            // Counted without the status filter: these are the numbers the filter itself offers.
            (int active, int inactive, int all) = await _repository.GetGroupCountsAsync(
                request.Search,
                request.ProductId,
                cancellationToken);

            statusCounts = new ProductWorkRateGroupCounts
            {
                Active = active,
                Inactive = inactive,
                All = all,
            };
        }

        return new GetProductWorkRatesResponse
        {
            Items = rates
                .Select(r =>
                {
                    activeVersionsByWorkRateId.TryGetValue(r.WorkRateId, out WorkRateVersion? version);

                    return ProductWorkRateDtoMapper.Map(r, version);
                })
                .ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
            StatusCounts = statusCounts,
        };
    }
}
