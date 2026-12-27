using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Application.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Billing.Api.Controllers;

/// <summary>
/// Read-only endpoints that expose the tenant plan and current usage to the frontend.
/// </summary>
[ApiController]
[Route("api/billing")]
[Authorize]
public class BillingController : ControllerBase
{
    private readonly IMediator _mediator;

    public BillingController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Returns the plan and effective limits of the current tenant.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tenant plan.</returns>
    [HttpGet("plan")]
    [ProducesResponseType(typeof(GetTenantPlanResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetTenantPlanResponse>> GetPlan(CancellationToken cancellationToken)
    {
        GetTenantPlanResponse response = await _mediator.Send(new GetTenantPlanQuery(), cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Returns current usage of the tenant against the plan limits for the current UTC month.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tenant usage.</returns>
    [HttpGet("usage")]
    [ProducesResponseType(typeof(GetTenantUsageResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetTenantUsageResponse>> GetUsage(CancellationToken cancellationToken)
    {
        GetTenantUsageResponse response = await _mediator.Send(new GetTenantUsageQuery(), cancellationToken);
        return Ok(response);
    }
}
