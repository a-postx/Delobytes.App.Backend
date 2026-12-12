using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.Suppliers;

/// <summary>
/// Returns the supplier list, optionally filtered by status and search term, sorted and always paged.
/// </summary>
/// <remarks>
/// <c>Skip</c>/<c>Take</c> are always applied after filtering and ordering; an omitted
/// <see cref="Page"/> means the first page. <see cref="GetSuppliersResponse.TotalCount"/> describes
/// the unpaged result set. Out-of-range <see cref="PageSize"/> is clamped, never rejected.
/// </remarks>
public class GetSuppliersQuery : IRequest<GetSuppliersResponse>
{
    /// <summary>
    /// Optional status filter. When omitted, suppliers of both statuses are returned and the
    /// caller is responsible for filtering (per-status counts are returned when
    /// <see cref="IncludeCounts"/> is set).
    /// </summary>
    public bool? IsActive { get; set; }

    /// <summary>
    /// Optional free-text filter over the name and INN: case-insensitive substring match. Blank or
    /// whitespace-only values mean "no search". The value is trimmed and capped at 200 characters.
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
    /// Sort key, resolved against a whitelist: name, inn, createdAt.
    /// Unknown or missing values fall back to name.
    /// </summary>
    public string? SortBy { get; set; }

    /// <summary>
    /// Sort direction: "asc" (default) or "desc". Any other value falls back to ascending.
    /// </summary>
    public string? SortDir { get; set; }

    /// <summary>
    /// When true, <see cref="GetSuppliersResponse.StatusCounts"/> is populated with per-status
    /// totals computed over the whole searched result set, so tab counters stay correct while the
    /// list itself is paged.
    /// </summary>
    public bool IncludeCounts { get; set; }
}

public class GetSuppliersResponse
{
    /// <summary>
    /// Rows of the requested page. The list is never longer than <see cref="PageSize"/>.
    /// </summary>
    public IReadOnlyList<SupplierItem> Items { get; set; } = new List<SupplierItem>();

    /// <summary>
    /// Total number of suppliers matching the filters, ignoring pagination.
    /// </summary>
    public int TotalCount { get; set; }

    /// <summary>Page that was served (1-based).</summary>
    public int Page { get; set; } = 1;

    /// <summary>Page size that was applied, after clamping.</summary>
    public int PageSize { get; set; }

    /// <summary>
    /// Per-status totals, present only when the request asked for counts.
    /// </summary>
    public SupplierStatusCounts? StatusCounts { get; set; }
}

/// <summary>
/// Per-status supplier totals, independent of the active status filter.
/// </summary>
public class SupplierStatusCounts
{
    public int Active { get; set; }

    public int Inactive { get; set; }

    /// <summary>Total across both statuses.</summary>
    public int All { get; set; }
}

public class SupplierItem
{
    public Guid Id { get; set; }

    public string Inn { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public class GetSuppliersQueryHandler : IRequestHandler<GetSuppliersQuery, GetSuppliersResponse>
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;
    private const int MinPageSize = 1;

    private readonly ISupplierRepository _repository;

    public GetSuppliersQueryHandler(ISupplierRepository repository)
    {
        _repository = repository;
    }

    public async Task<GetSuppliersResponse> Handle(GetSuppliersQuery request, CancellationToken cancellationToken)
    {
        int page = Math.Max(request.Page ?? 1, 1);
        int pageSize = Math.Clamp(request.PageSize ?? DefaultPageSize, MinPageSize, MaxPageSize);
        int skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        bool descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);

        (int totalCount, IReadOnlyList<Supplier> suppliers) = await _repository.GetPagedAsync(
            request.IsActive,
            request.Search,
            skip,
            pageSize,
            request.SortBy,
            descending,
            cancellationToken);

        GetSuppliersResponse response = new()
        {
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
            Items = suppliers.Select(s => new SupplierItem
            {
                Id = s.Id,
                Inn = s.Inn,
                Name = s.Name,
                Description = s.Description,
                Phone = s.Phone,
                Email = s.Email,
                IsActive = s.IsActive,
                CreatedAt = s.CreatedAt,
            }).ToList(),
        };

        if (request.IncludeCounts)
        {
            (int active, int inactive, int all) = await _repository.GetStatusCountsAsync(
                cancellationToken,
                request.Search);

            response.StatusCounts = new SupplierStatusCounts
            {
                Active = active,
                Inactive = inactive,
                All = all,
            };
        }

        return response;
    }
}
