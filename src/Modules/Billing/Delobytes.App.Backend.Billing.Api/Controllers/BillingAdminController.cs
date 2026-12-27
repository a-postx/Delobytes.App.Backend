using Delobytes.App.Backend.Billing.Api.Filters;
using Delobytes.App.Backend.Billing.Application.Commands;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Application.Queries;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Delobytes.App.Backend.Billing.Api.Controllers;

/// <summary>
/// Back-office billing endpoints protected by the shared <c>X-BackOffice-Key</c> header.
/// </summary>
[ApiController]
[Route("api/billing/admin")]
[ServiceFilter(typeof(BackOfficeApiKeyFilter))]
public class BillingAdminController : ControllerBase
{
    private readonly IMediator _mediator;

    public BillingAdminController(IMediator mediator)
    {
        _mediator = mediator;
    }

    /// <summary>
    /// Lists invoices across tenants with optional status and tenant filters.
    /// </summary>
    [HttpGet("invoices")]
    [ProducesResponseType(typeof(GetInvoicesResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<GetInvoicesResponse>> GetInvoices(
        [FromQuery] string? status,
        [FromQuery] Guid? tenantId,
        CancellationToken cancellationToken)
    {
        GetInvoicesResponse response = await _mediator.Send(
            new GetAdminInvoicesQuery { Status = status, TenantId = tenantId },
            cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Confirms a bank payment and activates or extends the tenant subscription.
    /// </summary>
    [HttpPost("invoices/{invoiceId:guid}/confirm-payment")]
    [ProducesResponseType(typeof(InvoiceResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<InvoiceResponse>> ConfirmPayment(
        Guid invoiceId,
        [FromBody] ConfirmInvoicePaymentRequest request,
        CancellationToken cancellationToken)
    {
        string actor = ResolveActor(request.Actor);
        InvoiceResponse response = await _mediator.Send(
            new ConfirmInvoicePaymentCommand
            {
                InvoiceId = invoiceId,
                Actor = actor,
                Comment = request.Comment,
            },
            cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Manually suspends a tenant subscription.
    /// </summary>
    [HttpPost("subscriptions/{tenantId:guid}/suspend")]
    [ProducesResponseType(typeof(AdminSubscriptionResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminSubscriptionResponse>> Suspend(
        Guid tenantId,
        [FromBody] SubscriptionActionRequest request,
        CancellationToken cancellationToken)
    {
        AdminSubscriptionResponse response = await _mediator.Send(
            new SuspendSubscriptionCommand
            {
                TenantId = tenantId,
                Actor = ResolveActor(request.Actor),
                Reason = request.Reason ?? string.Empty,
            },
            cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Resumes a manually suspended subscription when its period is still active.
    /// </summary>
    [HttpPost("subscriptions/{tenantId:guid}/resume")]
    [ProducesResponseType(typeof(AdminSubscriptionResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminSubscriptionResponse>> Resume(
        Guid tenantId,
        [FromBody] SubscriptionActionRequest? request,
        CancellationToken cancellationToken)
    {
        AdminSubscriptionResponse response = await _mediator.Send(
            new ResumeSubscriptionCommand
            {
                TenantId = tenantId,
                Actor = ResolveActor(request?.Actor),
            },
            cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Sets manual per-tenant entitlement overrides.
    /// </summary>
    [HttpPut("subscriptions/{tenantId:guid}/override")]
    [ProducesResponseType(typeof(AdminSubscriptionResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminSubscriptionResponse>> SetOverride(
        Guid tenantId,
        [FromBody] SetEntitlementOverrideRequest request,
        CancellationToken cancellationToken)
    {
        AdminSubscriptionResponse response = await _mediator.Send(
            new SetEntitlementOverrideCommand
            {
                TenantId = tenantId,
                MaxConnections = request.MaxConnections,
                MaxUsers = request.MaxUsers,
                MaxSkus = request.MaxSkus,
                MaxOrdersPerPeriod = request.MaxOrdersPerPeriod,
                MaxBackgroundJobsParallelism = request.MaxBackgroundJobsParallelism,
                Reason = request.Reason ?? string.Empty,
                Actor = ResolveActor(request.Actor),
            },
            cancellationToken);
        return Ok(response);
    }

    private string ResolveActor(string? bodyActor)
    {
        string? headerActor = Request.Headers["X-BackOffice-Actor"].FirstOrDefault();
        return !string.IsNullOrWhiteSpace(headerActor)
            ? headerActor.Trim()
            : bodyActor?.Trim() ?? string.Empty;
    }
}

/// <summary>
/// Request body for confirming an invoice payment.
/// </summary>
public class ConfirmInvoicePaymentRequest
{
    public string? Actor { get; set; }

    public string? Comment { get; set; }
}

/// <summary>
/// Request body for subscription actions.
/// </summary>
public class SubscriptionActionRequest
{
    public string? Actor { get; set; }

    public string? Reason { get; set; }
}

/// <summary>
/// Request body for setting entitlement overrides.
/// </summary>
public class SetEntitlementOverrideRequest
{
    public string? Actor { get; set; }

    public string? Reason { get; set; }

    public int? MaxConnections { get; set; }

    public int? MaxUsers { get; set; }

    public int? MaxSkus { get; set; }

    public int? MaxOrdersPerPeriod { get; set; }

    public int? MaxBackgroundJobsParallelism { get; set; }
}
