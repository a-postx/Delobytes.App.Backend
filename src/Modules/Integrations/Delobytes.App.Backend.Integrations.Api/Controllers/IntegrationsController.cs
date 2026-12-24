using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Integrations.Application.Commands;
using Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;
using Delobytes.App.Backend.Integrations.Application.DTOs.Channels;
using Delobytes.App.Backend.Integrations.Application.DTOs.Connections;
using Delobytes.App.Backend.Integrations.Application.DTOs.Jobs;
using Delobytes.App.Backend.Integrations.Application.DTOs.Sync;
using Delobytes.App.Backend.Integrations.Application.Extensions;
using Delobytes.App.Backend.Integrations.Application.Queries;
using Delobytes.App.Backend.Integrations.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Integrations.Api.Controllers;

[ApiController]
[Route("api/integrations")]
[Authorize]
public class IntegrationsController : ControllerBase
{
    private readonly IMediator _mediator;

    public IntegrationsController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Get the available channels.
    /// </summary>
    [HttpGet("channels")]
    public async Task<ActionResult<GetAvailableChannelsResponse>> GetChannels(CancellationToken cancellationToken)
    {
        GetAvailableChannelsResponse response = await _mediator.Send(
            new GetAvailableChannelsQuery(), cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Get the current connections.
    /// </summary>
    [HttpGet("connections")]
    public async Task<ActionResult<GetConnectionsResponse>> GetConnections(CancellationToken cancellationToken)
    {
        GetConnectionsResponse response = await _mediator.Send(
            new GetConnectionsQuery(), cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Get the sales channel catalogue: every active template plus the tenant's connection state.
    /// </summary>
    /// <remarks>
    /// The card is the marketplace, so the response always contains all templates. A card with no
    /// connection is <c>Available</c>, one waiting for its Catalog.Channel is <c>Provisioning</c>.
    /// </remarks>
    [HttpGet("catalog")]
    [ProducesResponseType(typeof(GetCatalogResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetCatalogResponse>> GetCatalog(CancellationToken cancellationToken)
    {
        GetCatalogResponse response = await _mediator.Send(new GetCatalogQuery(), cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Connects the tenant to the marketplace behind the card. Credentials are validated here; the
    /// channel is created by Catalog from the published event, so the response is returned before
    /// the channel row exists.
    /// </summary>
    [HttpPost("catalog/{templateCode}/connect")]
    [ProducesResponseType(typeof(ConnectChannelResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ConnectChannelResponse>> ConnectChannel(
        string templateCode,
        [FromBody] ConnectChannelRequest request,
        CancellationToken cancellationToken)
    {
        ConnectChannelResponse response = await _mediator.Send(
            new ConnectChannelCommand
            {
                TemplateCode = templateCode,
                ApiKey = request.ApiKey,
                ApiSecret = request.ApiSecret,
                Settings = request.Settings,
            },
            cancellationToken);

        return CreatedAtAction(nameof(GetCatalog), null, response);
    }

    /// <summary>
    /// Pauses a connection: synchronization stops, the channel and its data stay, the key is kept.
    /// </summary>
    [HttpPost("connections/{id:guid}/pause")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> PauseConnection(Guid id, CancellationToken cancellationToken)
    {
        await _mediator.Send(new PauseConnectionCommand { Id = id }, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Resumes a paused connection without re-entering the key. A connection whose provisioning failed
    /// is re-provisioned instead.
    /// </summary>
    [HttpPost("connections/{id:guid}/resume")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ResumeConnection(Guid id, CancellationToken cancellationToken)
    {
        await _mediator.Send(new ResumeConnectionCommand { Id = id }, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Returns the tenant-wide synchronization status: the last success, last attempt, schedule
    /// and staleness of every connection/job type stream.
    /// </summary>
    [HttpGet("sync-status")]
    [ProducesResponseType(typeof(GetSyncStatusResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetSyncStatusResponse>> GetSyncStatus(CancellationToken cancellationToken)
    {
        GetSyncStatusResponse response = await _mediator.Send(new GetSyncStatusQuery(), cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Returns one page of job runs of any type for the current tenant. An omitted page means the
    /// first page; the endpoint never returns the whole history in one response.
    /// </summary>
    [HttpGet("jobs")]
    [ProducesResponseType(typeof(GetJobsResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetJobsResponse>> GetJobs(
        [FromQuery] string? type,
        [FromQuery] string[]? types,
        [FromQuery] Guid? connectionId,
        [FromQuery] JobStatus[]? status,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDir,
        CancellationToken cancellationToken)
    {
        GetJobsResponse response = await _mediator.Send(
            new GetJobsQuery
            {
                Type = type,
                Types = types,
                ConnectionId = connectionId,
                Status = status,
                Page = page,
                PageSize = pageSize,
                SortBy = sortBy,
                SortDir = sortDir,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>
    /// Returns a single job run of any type.
    /// </summary>
    [HttpGet("jobs/{id:guid}")]
    [ProducesResponseType(typeof(JobDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<JobDto>> GetJob(Guid id, CancellationToken cancellationToken)
    {
        JobDto response = await _mediator.Send(new GetJobQuery { JobRunId = id }, cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Starts a job run of the given type. Only products import is manually startable; orders
    /// import is driven by the scheduler.
    /// </summary>
    /// <remarks>
    /// The Administrator restriction is enforced by the IRequireRole MediatR behaviour on
    /// <see cref="StartJobCommand"/> rather than by an [Authorize(Roles = ...)] attribute: the
    /// JWT pipeline clears the inbound claim map and issues the role as a raw "role" claim, so
    /// the framework's RoleClaimType (ClaimTypes.Role) never matches and the attribute would
    /// reject every caller, administrators included.
    /// </remarks>
    [HttpPost("jobs/{type}")]
    [ProducesResponseType(typeof(StartJobResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<StartJobResponse>> StartJob(
        string type,
        [FromBody] StartJobRequest request,
        CancellationToken cancellationToken)
    {
        if (!JobTypeExtensions.TryFromString(type, out JobType jobType))
        {
            return BadRequest(ErrorResponse.FromCode(
                IntegrationsErrorCodes.UnknownJobType,
                $"Неизвестный тип задачи '{type}'."));
        }

        StartJobResponse response = await _mediator.Send(
            new StartJobCommand
            {
                JobType = jobType,
                ConnectionId = request.ConnectionId,
            },
            cancellationToken);

        return AcceptedAtAction(nameof(GetJob), new { id = response.JobRunId }, response);
    }

    /// <summary>
    /// Starts an operator-triggered finance re-import of an explicit date range. This is the
    /// recovery path for a late report, a re-issued period or a lost event; the watermark is not
    /// advanced by the request itself.
    /// </summary>
    /// <param name="request">Connection, job type and range.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The identifier of the created job run.</returns>
    [HttpPost("finance-import")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult> StartFinanceImport(
        [FromBody] StartFinanceImportRequest request,
        CancellationToken cancellationToken)
    {
        if (!JobTypeExtensions.TryFromString(request.Type, out JobType jobType))
        {
            return BadRequest(ErrorResponse.FromCode(
                IntegrationsErrorCodes.UnknownJobType,
                $"Неизвестный тип задачи '{request.Type}'."));
        }

        Guid jobRunId = await _mediator.Send(
            new StartFinanceImportCommand
            {
                ConnectionId = request.ConnectionId,
                JobType = jobType,
                FromDate = request.FromDate,
                ToDate = request.ToDate,
            },
            cancellationToken);

        return Accepted(new { JobRunId = jobRunId });
    }

    /// <summary>
    /// Requests cancellation of a job run. Job types started by the scheduler are not cancellable.
    /// </summary>
    [HttpDelete("jobs/{id:guid}/cancel")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelJob(Guid id, CancellationToken cancellationToken)
    {
        await _mediator.Send(new CancelJobCommand { JobRunId = id }, cancellationToken);
        return NoContent();
    }
}
