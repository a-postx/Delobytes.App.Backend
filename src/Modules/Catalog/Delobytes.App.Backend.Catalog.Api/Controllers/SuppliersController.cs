using Delobytes.App.Backend.Catalog.Application.Commands.Suppliers;
using Delobytes.App.Backend.Catalog.Application.Queries.Suppliers;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Catalog.Api.Controllers;

/// <summary>
/// CRUD endpoints for the Suppliers catalog.
/// </summary>
[ApiController]
[Route("api/catalogs/suppliers")]
[Authorize]
public class SuppliersController : ControllerBase
{
    private readonly IMediator _mediator;

    public SuppliersController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns one page of suppliers filtered by status and search term, sorted.
    /// Omitted isActive means both statuses; an omitted page means the first page — the endpoint
    /// never returns the whole catalog in one response.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(GetSuppliersResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetSuppliersResponse>> GetSuppliers(
        [FromQuery] bool? isActive,
        [FromQuery] string? search,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDir,
        [FromQuery] bool? includeCounts,
        CancellationToken cancellationToken)
    {
        GetSuppliersResponse response = await _mediator.Send(
            new GetSuppliersQuery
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

    /// <summary>Gets the supplier by ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<GetSupplierResponse>> GetById(Guid id, CancellationToken cancellationToken)
    {
        GetSupplierResponse response = await _mediator.Send(
            new GetSupplierQuery { Id = id },
            cancellationToken);

        return Ok(response);
    }

    /// <summary>Creates the supplier.</summary>
    [HttpPost]
    public async Task<ActionResult<CreateSupplierResponse>> Create(
        [FromBody] CreateSupplierRequest request,
        CancellationToken cancellationToken)
    {
        CreateSupplierResponse response = await _mediator.Send(
            new CreateSupplierCommand
            {
                Inn = request.Inn,
                Name = request.Name,
                Description = request.Description,
                Phone = request.Phone,
                Email = request.Email,
            },
            cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = response.Id }, response);
    }

    /// <summary>Updates the supplier.</summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult> Update(
        Guid id,
        [FromBody] UpdateSupplierRequest request,
        CancellationToken cancellationToken)
    {
        await _mediator.Send(
            new UpdateSupplierCommand
            {
                Id = id,
                Inn = request.Inn,
                Name = request.Name,
                Description = request.Description,
                Phone = request.Phone,
                Email = request.Email,
                IsActive = request.IsActive,
            },
            cancellationToken);

        return NoContent();
    }

    /// <summary>Deletes the supplier.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        DeleteSupplierResponse response = await _mediator.Send(
            new DeleteSupplierCommand { Id = id },
            cancellationToken);

        return NoContent();
    }
}

/// <summary>Request body for creating a supplier.</summary>
public class CreateSupplierRequest
{
    public string Inn { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }
}

/// <summary>Request body for updating a supplier.</summary>
public class UpdateSupplierRequest
{
    public string Inn { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public bool IsActive { get; set; }
}
