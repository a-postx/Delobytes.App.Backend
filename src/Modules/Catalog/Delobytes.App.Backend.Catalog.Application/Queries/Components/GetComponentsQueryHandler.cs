using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.Components;

/// <summary>
/// Returns the component list, optionally filtered by search term, sorted and always paged.
/// </summary>
/// <remarks>
/// Pagination is mandatory: there is no request that returns the whole matching set.
/// <c>Skip</c>/<c>Take</c> are always applied after filtering and ordering; an omitted
/// <see cref="Page"/> means the first page. <see cref="GetComponentsResponse.TotalCount"/>
/// describes the unpaged result set, so a caller that needs every component (the product BOM
/// editor) walks the pages. Out-of-range <see cref="PageSize"/> is clamped, never rejected.
/// </remarks>
public class GetComponentsQuery : IRequest<GetComponentsResponse>
{
    /// <summary>
    /// Optional status filter. When omitted, components of both statuses are returned and the
    /// caller is responsible for filtering (per-status counts are returned when
    /// <see cref="IncludeCounts"/> is set).
    /// </summary>
    public bool? IsActive { get; set; }

    /// <summary>
    /// Optional free-text filter over the component name: case-insensitive substring match.
    /// Blank or whitespace-only values are treated as "no search". The value is trimmed and
    /// capped at 200 characters.
    /// </summary>
    public string? Search { get; set; }

    /// <summary>
    /// 1-based page number. Omitted means page 1; values below 1 are treated as page 1.
    /// Pagination is always applied, so no value of this property returns the whole catalog.
    /// </summary>
    public int? Page { get; set; }

    /// <summary>
    /// Page size, clamped to 1..200. Applied on every request; omitted means the default of 50.
    /// </summary>
    public int? PageSize { get; set; }

    /// <summary>
    /// Sort key, resolved against a whitelist: name, supplier, validFrom, createdAt.
    /// Unknown or missing values fall back to name.
    /// </summary>
    public string? SortBy { get; set; }

    /// <summary>
    /// Sort direction: "asc" (default) or "desc". Any other value falls back to ascending.
    /// </summary>
    public string? SortDir { get; set; }

    /// <summary>
    /// When true, <see cref="GetComponentsResponse.StatusCounts"/> is populated with per-status
    /// totals computed over the whole (unpaged) result set, so tab counters stay correct
    /// while the list itself is paged. The same search filter is applied, so the counters
    /// describe the current search results rather than the whole catalog.
    /// </summary>
    public bool IncludeCounts { get; set; }
}

public class GetComponentsResponse
{
    /// <summary>
    /// Rows of the requested page. The list is never longer than <see cref="PageSize"/>.
    /// </summary>
    public IReadOnlyList<ComponentItem> Items { get; set; } = new List<ComponentItem>();

    /// <summary>
    /// Total number of components matching the search filter, ignoring pagination.
    /// </summary>
    public int TotalCount { get; set; }

    /// <summary>Page that was served (1-based).</summary>
    public int Page { get; set; } = 1;

    /// <summary>Page size that was applied, after clamping.</summary>
    public int PageSize { get; set; }

    /// <summary>
    /// Per-status totals, present only when the request asked for counts. Lets the client
    /// render tab counters for a paged list in a single round trip.
    /// </summary>
    public ComponentStatusCounts? StatusCounts { get; set; }
}

/// <summary>
/// Per-status component totals, independent of the active status filter.
/// </summary>
public class ComponentStatusCounts
{
    public int Active { get; set; }

    public int Inactive { get; set; }

    /// <summary>Total across both statuses.</summary>
    public int All { get; set; }
}

public class ComponentItem
{
    public Guid Id { get; set; }

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public Domain.Enums.Unit Unit { get; set; }

    /// <summary>Категория компонента, определяющая статью себестоимости.</summary>
    public ComponentCategory Category { get; set; } = ComponentCategory.Material;

    /// <summary>Currently active price version, or null when the component has no active price.</summary>
    public ComponentPriceDto? ActivePrice { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public class GetComponentsQueryHandler : IRequestHandler<GetComponentsQuery, GetComponentsResponse>
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;
    private const int MinPageSize = 1;

    private readonly IComponentRepository _repository;

    public GetComponentsQueryHandler(IComponentRepository repository)
    {
        _repository = repository;
    }

    public async Task<GetComponentsResponse> Handle(GetComponentsQuery request, CancellationToken cancellationToken)
    {
        int page = Math.Max(request.Page ?? 1, 1);
        int pageSize = Math.Clamp(request.PageSize ?? DefaultPageSize, MinPageSize, MaxPageSize);
        int skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        int take = pageSize;

        bool descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);

        (int totalCount, IReadOnlyList<Component> components) = await _repository.GetPagedAsync(
            request.IsActive,
            skip,
            take,
            request.SortBy,
            descending,
            cancellationToken,
            request.Search);

        GetComponentsResponse response = new()
        {
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
            Items = components.Select(c => new ComponentItem
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
                Unit = c.Unit,
                Category = c.Category,
                ActivePrice = ComponentPriceMapper.Map(c.Prices.FirstOrDefault(p => p.IsActive)),
                IsActive = c.IsActive,
                CreatedAt = c.CreatedAt,
            }).ToList(),
        };

        if (request.IncludeCounts)
        {
            (int active, int inactive, int all) = await _repository.GetStatusCountsAsync(cancellationToken, request.Search);
            response.StatusCounts = new ComponentStatusCounts
            {
                Active = active,
                Inactive = inactive,
                All = all,
            };
        }

        return response;
    }
}
