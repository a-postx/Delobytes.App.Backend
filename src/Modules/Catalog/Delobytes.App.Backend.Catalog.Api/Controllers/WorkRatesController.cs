using Delobytes.App.Backend.Catalog.Application.Commands.WorkRates;
using Delobytes.App.Backend.Catalog.Application.Queries.WorkRates;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Catalog.Api.Controllers;

/// <summary>
/// CRUD endpoints for the Work Rates catalog.
/// Wage changes are versioned: POST /{id}/versions appends a new wage version and
/// deactivates the previous one, while PUT /{id} touches descriptive fields only.
/// </summary>
[ApiController]
[Route("api/catalogs/work-rates")]
[Authorize]
public class WorkRatesController : ControllerBase
{
    private readonly IMediator _mediator;

    public WorkRatesController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns one page of work rates filtered by status and search term, sorted.
    /// Omitted isActive means both statuses; an omitted page means the first page — the endpoint
    /// never returns the whole catalog in one response.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(GetWorkRatesResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetWorkRatesResponse>> GetAll(
        [FromQuery] bool? isActive,
        [FromQuery] string? search,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDir,
        [FromQuery] bool? includeCounts,
        CancellationToken cancellationToken)
    {
        GetWorkRatesResponse response = await _mediator.Send(
            new GetWorkRatesQuery
            {
                IsActive = isActive,
                Search = search,
                Page = page,
                PageSize = pageSize,
                SortBy = sortBy,
                SortDir = sortDir,
                IncludeCounts = includeCounts ?? false,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>Gets the work rate by ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<GetWorkRateResponse>> GetById(Guid id, CancellationToken cancellationToken)
    {
        GetWorkRateResponse response = await _mediator.Send(
            new GetWorkRateQuery { Id = id },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>Creates the work rate.</summary>
    [HttpPost]
    public async Task<ActionResult<CreateWorkRateResponse>> Create(
        [FromBody] CreateWorkRateApiRequest request,
        CancellationToken cancellationToken)
    {
        CreateWorkRateResponse response = await _mediator.Send(
            new CreateWorkRateCommand
            {
                Name = request.Name,
                DailyWage = request.DailyWage,
                ValidFrom = request.ValidFrom,
            },
            cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = response.Id }, response);
    }

    /// <summary>Updates the work rate.</summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult> Update(
        Guid id,
        [FromBody] UpdateWorkRateApiRequest request,
        CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new UpdateWorkRateCommand
            {
                Id = id,
                Name = request.Name,
                IsActive = request.IsActive,
            },
            cancellationToken);

        return NoContent();
    }

    /// <summary>Appends a new wage version for the work rate.</summary>
    [HttpPost("{id:guid}/versions")]
    public async Task<ActionResult<CreateWorkRateVersionResponse>> CreateVersion(
        Guid id,
        [FromBody] CreateWorkRateVersionApiRequest request,
        CancellationToken cancellationToken)
    {
        CreateWorkRateVersionResponse response = await _mediator.Send(
            new CreateWorkRateVersionCommand
            {
                WorkRateId = id,
                DailyWage = request.DailyWage,
                ValidFrom = request.ValidFrom,
            },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>Deletes the work rate.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new DeleteWorkRateCommand { Id = id },
            cancellationToken);

        return NoContent();
    }
}

public class CreateWorkRateApiRequest
{
    public string Name { get; set; } = default!;

    public decimal DailyWage { get; set; }

    public DateOnly ValidFrom { get; set; }
}

/// <summary>Request body for updating descriptive fields of a work rate.</summary>
public class UpdateWorkRateApiRequest
{
    public string Name { get; set; } = default!;

    public bool IsActive { get; set; }
}

/// <summary>Request body for appending a new wage version.</summary>
public class CreateWorkRateVersionApiRequest
{
    public decimal DailyWage { get; set; }

    public DateOnly ValidFrom { get; set; }
}
