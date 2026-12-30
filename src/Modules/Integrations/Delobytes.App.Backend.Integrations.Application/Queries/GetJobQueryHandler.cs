using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Application.DTOs.Jobs;
using Delobytes.App.Backend.Integrations.Application.Extensions;
using Delobytes.App.Backend.Integrations.Application.Interfaces;
using Delobytes.App.Backend.Integrations.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Integrations.Application.Queries;

/// <summary>
/// Returns a single job run of any type by its identifier.
/// </summary>
public class GetJobQuery : IRequest<JobDto>
{
    public Guid JobRunId { get; set; }
}

public class GetJobQueryHandler : IRequestHandler<GetJobQuery, JobDto>
{
    private readonly IJobRunRepository _jobRunRepository;

    public GetJobQueryHandler(IJobRunRepository jobRunRepository)
    {
        _jobRunRepository = jobRunRepository;
    }

    public async Task<JobDto> Handle(GetJobQuery request, CancellationToken cancellationToken)
    {
        JobRun? jobRun = await _jobRunRepository.GetByIdAsync(request.JobRunId, cancellationToken) ?? throw new AppException(IntegrationsErrorCodes.JobNotFound);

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
            NotBefore = jobRun.NotBefore,
            CompletedAt = jobRun.CompletedAt,
            Error = jobRun.Error,
        };
    }
}
