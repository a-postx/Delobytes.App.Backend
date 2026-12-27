using Delobytes.App.Backend.Billing.Application.Commands;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Application.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Billing.Api.Controllers;

/// <summary>
/// Tenant-facing billing endpoints: current plan, usage, purchasable plans, invoices and documents.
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
    /// Returns the plan, subscription state and effective limits of the current tenant.
    /// </summary>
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
    [HttpGet("usage")]
    [ProducesResponseType(typeof(GetTenantUsageResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetTenantUsageResponse>> GetUsage(CancellationToken cancellationToken)
    {
        GetTenantUsageResponse response = await _mediator.Send(new GetTenantUsageQuery(), cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Returns the public catalog of purchasable paid plans.
    /// </summary>
    [HttpGet("plans")]
    [ProducesResponseType(typeof(GetBillingPlansResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetBillingPlansResponse>> GetPlans(CancellationToken cancellationToken)
    {
        GetBillingPlansResponse response = await _mediator.Send(new GetBillingPlansQuery(), cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Returns invoices raised for the current tenant.
    /// </summary>
    [HttpGet("invoices")]
    [ProducesResponseType(typeof(GetInvoicesResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetInvoicesResponse>> GetInvoices(CancellationToken cancellationToken)
    {
        GetInvoicesResponse response = await _mediator.Send(new GetTenantInvoicesQuery(), cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Creates a bank-transfer invoice for the selected paid plan. Requires Administrator role.
    /// </summary>
    [HttpPost("invoices")]
    [ProducesResponseType(typeof(InvoiceResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<InvoiceResponse>> CreateInvoice(
        [FromBody] CreateInvoiceRequest request,
        CancellationToken cancellationToken)
    {
        InvoiceResponse response = await _mediator.Send(
            new CreateInvoiceCommand { PlanCode = request.PlanCode },
            cancellationToken);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    /// <summary>
    /// Cancels an unpaid invoice of the current tenant. Requires Administrator role.
    /// </summary>
    [HttpPost("invoices/{invoiceId:guid}/cancel")]
    [ProducesResponseType(typeof(InvoiceResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<InvoiceResponse>> CancelInvoice(
        Guid invoiceId,
        CancellationToken cancellationToken)
    {
        InvoiceResponse response = await _mediator.Send(
            new CancelInvoiceCommand { InvoiceId = invoiceId },
            cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Returns printable HTML of an invoice or act. The act is available only after payment confirmation.
    /// </summary>
    [HttpGet("invoices/{invoiceId:guid}/documents/{kind}")]
    [Produces("text/html")]
    public async Task<IActionResult> GetInvoiceDocument(
        Guid invoiceId,
        string kind,
        CancellationToken cancellationToken)
    {
        InvoiceDocumentResponse document = await _mediator.Send(
            new GetInvoiceDocumentQuery { InvoiceId = invoiceId, Kind = kind },
            cancellationToken);
        return Content(document.Content, document.ContentType);
    }
}

/// <summary>
/// Request body for creating an invoice.
/// </summary>
public class CreateInvoiceRequest
{
    public string PlanCode { get; set; } = default!;
}
