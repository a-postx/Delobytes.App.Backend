using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Application.DTOs.Jobs;
using Delobytes.App.Backend.Integrations.Application.Extensions;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using MediatR;

namespace Delobytes.App.Backend.Integrations.Application.Queries;

/// <summary>
/// Tenant-scoped listing of job runs of any type, with optional type/connection/status filters
/// and mandatory paging.
/// </summary>
public class GetJobsQuery : IRequest<GetJobsResponse>
{
    /// <summary>
    /// Gets or sets the API type token filter ("products-import", "wb-orders-import"). Null means
    /// "all types"; an unrecognised token is rejected instead of silently returning everything.
    /// </summary>
    public string? Type { get; set; }

    /// <summary>
    /// Gets or sets additional API type token filters. Combined with <see cref="Type"/>; unknown
    /// tokens are rejected the same way.
    /// </summary>
    public string[]? Types { get; set; }

    /// <summary>
    /// Gets or sets the connection filter. Null means "all connections of the tenant".
    /// </summary>
    public Guid? ConnectionId { get; set; }

    /// <summary>
    /// Gets or sets the status filter. Null or empty means "all statuses".
    /// </summary>
    public JobStatus[]? Status { get; set; }

    /// <summary>
    /// Gets or sets the 1-based page number. Omitted means page 1; values below 1 are treated as
    /// page 1. Paging is always applied, so no value of this property returns every matching run.
    /// </summary>
    public int? Page { get; set; }

    /// <summary>
    /// Gets or sets the page size, clamped to 1..200. Applied on every request; omitted means 50.
    /// </summary>
    public int? PageSize { get; set; }

    /// <summary>
    /// Gets or sets the sort key, resolved against a whitelist: createdAt (default) or completedAt.
    /// Unknown or missing values fall back to createdAt.
    /// </summary>
    public string? SortBy { get; set; }

    /// <summary>
    /// Gets or sets the sort direction: "desc" (default, newest first) or "asc".
    /// </summary>
    public string? SortDir { get; set; }
}

public class GetJobsQueryHandler : IRequestHandler<GetJobsQuery, GetJobsResponse>
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;
    private const int MinPageSize = 1;

    private readonly IJobRunRepository _jobRunRepository;

    public GetJobsQueryHandler(IJobRunRepository jobRunRepository)
    {
        _jobRunRepository = jobRunRepository;
    }

    public async Task<GetJobsResponse> Handle(GetJobsQuery request, CancellationToken cancellationToken)
    {
        List<JobType> jobTypes = ParseJobTypes(request);

        int page = Math.Max(request.Page ?? 1, 1);
        int pageSize = Math.Clamp(request.PageSize ?? DefaultPageSize, MinPageSize, MaxPageSize);
        int skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        int take = pageSize;

        JobStatus[]? statuses = request.Status is { Length: > 0 } ? request.Status : null;
        bool descending = !string.Equals(request.SortDir, "asc", StringComparison.OrdinalIgnoreCase);

        (int totalCount, List<JobRun> jobRuns) = await _jobRunRepository.GetPagedAsync(
            jobTypes.Count > 0 ? jobTypes.ToArray() : null,
            request.ConnectionId,
            statuses,
            skip,
            take,
            request.SortBy,
            descending,
            cancellationToken);

        List<JobDto> jobs = jobRuns.Select(MapToDto).ToList();

        return new GetJobsResponse
        {
            Jobs = jobs,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }

    private static List<JobType> ParseJobTypes(GetJobsQuery request)
    {
        List<JobType> parsedTypes = new List<JobType>();

        if (!string.IsNullOrWhiteSpace(request.Type))
        {
            parsedTypes.Add(ParseJobType(request.Type));
        }

        if (request.Types is { Length: > 0 })
        {
            foreach (string token in request.Types)
            {
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                parsedTypes.Add(ParseJobType(token));
            }
        }

        return parsedTypes.Distinct().ToList();
    }

    private static JobType ParseJobType(string token)
    {
        if (!JobTypeExtensions.TryFromString(token, out JobType parsed))
        {
            throw new AppException(
                IntegrationsErrorCodes.UnknownJobType,
                $"Неизвестный тип задачи '{token}'. Допустимые значения: " +
                $"'{JobTypeExtensions.ProductsImport}', '{JobTypeExtensions.WbOrdersImport}', " +
                $"'{JobTypeExtensions.OzonOrdersImportFbo}', '{JobTypeExtensions.OzonOrdersImportFbs}', " +
                $"'{JobTypeExtensions.OzonProductsImport}'.");
        }

        return parsed;
    }

    private static JobDto MapToDto(JobRun jobRun)
    {
        return new JobDto
        {
            Id = jobRun.Id,
            Type = jobRun.JobType.ToStringCamelCase(),
            ConnectionId = jobRun.ConnectionId,
            Status = jobRun.Status,
            RecordsCreated = jobRun.RecordsCreated,
            RecordsUpdated = jobRun.RecordsUpdated,
            RecordsSkipped = jobRun.RecordsSkipped,
            RecordsFailed = jobRun.RecordsFailed,
            CreatedAt = jobRun.CreatedAt,
            StartedAt = jobRun.StartedAt,
            CompletedAt = jobRun.CompletedAt,
            Error = jobRun.Error,
        };
    }
}
