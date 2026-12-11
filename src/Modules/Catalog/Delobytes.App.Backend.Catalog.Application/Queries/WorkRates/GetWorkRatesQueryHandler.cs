using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.WorkRates;

/// <summary>
/// Returns the work rate list, optionally filtered by status and search term, sorted and always paged.
/// </summary>
/// <remarks>
/// Pagination is mandatory: there is no request that returns the whole catalog.
/// <c>Skip</c>/<c>Take</c> are always applied after filtering and ordering; an omitted
/// <see cref="Page"/> means the first page. <see cref="GetWorkRatesResponse.TotalCount"/> describes
/// the unpaged result set. Out-of-range <see cref="PageSize"/> is clamped, never rejected.
/// </remarks>
public class GetWorkRatesQuery : IRequest<GetWorkRatesResponse>
{
    /// <summary>
    /// Optional status filter. When omitted, work rates of both statuses are returned and the
    /// caller is responsible for filtering (per-status counts are returned when
    /// <see cref="IncludeCounts"/> is set).
    /// </summary>
    public bool? IsActive { get; set; }

    /// <summary>
    /// Optional free-text filter over the name: case-insensitive substring match. Blank or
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
    /// Sort key, resolved against a whitelist: name, validFrom, createdAt.
    /// Unknown or missing values fall back to name.
    /// </summary>
    public string? SortBy { get; set; }

    /// <summary>
    /// Sort direction: "asc" (default) or "desc". Any other value falls back to ascending.
    /// </summary>
    public string? SortDir { get; set; }

    /// <summary>
    /// When true, <see cref="GetWorkRatesResponse.StatusCounts"/> is populated with per-status
    /// totals computed over the whole searched result set, so tab counters stay correct while the
    /// list itself is paged.
    /// </summary>
    public bool IncludeCounts { get; set; }
}

public class GetWorkRatesResponse
{
    /// <summary>
    /// Rows of the requested page. The list is never longer than <see cref="PageSize"/>.
    /// </summary>
    public IReadOnlyList<WorkRateItem> Items { get; set; } = new List<WorkRateItem>();

    /// <summary>
    /// Total number of work rates matching the filters, ignoring pagination.
    /// </summary>
    public int TotalCount { get; set; }

    /// <summary>Page that was served (1-based).</summary>
    public int Page { get; set; } = 1;

    /// <summary>Page size that was applied, after clamping.</summary>
    public int PageSize { get; set; }

    /// <summary>
    /// Per-status totals, present only when the request asked for counts.
    /// </summary>
    public WorkRateStatusCounts? StatusCounts { get; set; }
}

/// <summary>
/// Per-status work rate totals, independent of the active status filter.
/// </summary>
public class WorkRateStatusCounts
{
    public int Active { get; set; }

    public int Inactive { get; set; }

    /// <summary>Total across both statuses.</summary>
    public int All { get; set; }
}

public class WorkRateItem
{
    public Guid Id { get; set; }

    public string Name { get; set; } = default!;

    /// <summary>
    /// Kept for backward compatibility: sourced from <see cref="ActiveVersion"/>, zero when there is none.
    /// </summary>
    public decimal DailyWage { get; set; }

    /// <summary>
    /// Kept for backward compatibility: sourced from <see cref="ActiveVersion"/>, default when there is none.
    /// </summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>Currently active wage version, or null when the work rate has no active wage.</summary>
    public WorkRateVersionDto? ActiveVersion { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public class GetWorkRatesQueryHandler : IRequestHandler<GetWorkRatesQuery, GetWorkRatesResponse>
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;
    private const int MinPageSize = 1;

    private readonly IWorkRateRepository _repository;
    private readonly IWorkRateVersionRepository _versionRepository;

    public GetWorkRatesQueryHandler(IWorkRateRepository repository, IWorkRateVersionRepository versionRepository)
    {
        _repository = repository;
        _versionRepository = versionRepository;
    }

    public async Task<GetWorkRatesResponse> Handle(GetWorkRatesQuery request, CancellationToken cancellationToken)
    {
        // Paging is unconditional: an omitted page means the first page, never the whole catalog.
        int page = Math.Max(request.Page ?? 1, 1);
        int pageSize = Math.Clamp(request.PageSize ?? DefaultPageSize, MinPageSize, MaxPageSize);
        int skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        bool descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);

        (int totalCount, IReadOnlyList<WorkRate> workRates) = await _repository.GetPagedAsync(
            request.IsActive,
            request.Search,
            skip,
            pageSize,
            request.SortBy,
            descending,
            cancellationToken);

        // One extra round trip for the whole page instead of one per row: active wage versions
        // are resolved for every work rate id at once, mirroring IComponentRepository.GetByIdsAsync.
        IReadOnlyDictionary<Guid, WorkRateVersion> activeVersionsByWorkRateId = await _versionRepository
            .GetActiveByWorkRateIdsAsync(workRates.Select(wr => wr.Id).ToList(), cancellationToken);

        GetWorkRatesResponse response = new()
        {
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
            Items = workRates.Select(wr =>
            {
                activeVersionsByWorkRateId.TryGetValue(wr.Id, out WorkRateVersion? activeVersion);

                return new WorkRateItem
                {
                    Id = wr.Id,
                    Name = wr.Name,
                    DailyWage = activeVersion?.DailyWage ?? 0m,
                    ValidFrom = activeVersion?.ValidFrom ?? default,
                    ActiveVersion = WorkRateVersionMapper.Map(activeVersion),
                    IsActive = wr.IsActive,
                    CreatedAt = wr.CreatedAt,
                };
            }).ToList(),
        };

        if (request.IncludeCounts)
        {
            (int active, int inactive, int all) = await _repository.GetStatusCountsAsync(
                cancellationToken,
                request.Search);

            response.StatusCounts = new WorkRateStatusCounts
            {
                Active = active,
                Inactive = inactive,
                All = all,
            };
        }

        return response;
    }
}
