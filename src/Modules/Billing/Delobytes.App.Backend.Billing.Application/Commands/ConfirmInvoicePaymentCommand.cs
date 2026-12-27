using System.Text.Json;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Tenancy;
using MediatR;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Application.Commands;

/// <summary>
/// Confirms a bank payment for an issued invoice and activates or extends the tenant subscription.
/// </summary>
public class ConfirmInvoicePaymentCommand : IRequest<InvoiceResponse>
{
    public Guid InvoiceId { get; set; }

    public string Actor { get; set; } = default!;

    public string? Comment { get; set; }
}

/// <summary>
/// Handles <see cref="ConfirmInvoicePaymentCommand"/>.
/// </summary>
public class ConfirmInvoicePaymentCommandHandler : IRequestHandler<ConfirmInvoicePaymentCommand, InvoiceResponse>
{
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly ITenantPlanStore _tenantPlanStore;
    private readonly IPlanRepository _planRepository;
    private readonly IBillingAuditRepository _auditRepository;
    private readonly TimeProvider _timeProvider;

    public ConfirmInvoicePaymentCommandHandler(
        IInvoiceRepository invoiceRepository,
        ITenantPlanStore tenantPlanStore,
        IPlanRepository planRepository,
        IBillingAuditRepository auditRepository,
        TimeProvider timeProvider)
    {
        _invoiceRepository = invoiceRepository;
        _tenantPlanStore = tenantPlanStore;
        _planRepository = planRepository;
        _auditRepository = auditRepository;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<InvoiceResponse> Handle(ConfirmInvoicePaymentCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Actor))
        {
            throw new AppException(ErrorCodes.Common.ValidationFailed, "Укажите, кто подтверждает оплату.");
        }

        Invoice invoice = await _invoiceRepository.FindByIdAsync(request.InvoiceId, cancellationToken)
            ?? throw new AppException(BillingErrorCodes.InvoiceNotFound);

        if (invoice.Status == InvoiceStatuses.Canceled)
        {
            throw new AppException(BillingErrorCodes.InvoiceAlreadyCanceled);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (invoice.Status == InvoiceStatuses.Paid)
        {
            return BillingResponseMapper.ToInvoiceResponse(invoice, now);
        }

        TenantPlanAssignment assignment = await _tenantPlanStore.FindAssignmentAsync(
            invoice.TenantId,
            cancellationToken) ?? throw new AppException(BillingErrorCodes.SubscriptionNotFound);

        Plan? plan = await _planRepository.FindByIdAsync(invoice.PlanId, cancellationToken);

        if (plan is null)
        {
            throw new AppException(BillingErrorCodes.PlanNotFound);
        }

        int periodMonths = plan.BillingPeriodMonths > 0 ? plan.BillingPeriodMonths : 1;
        TenantSubscriptionStatus currentStatus = SubscriptionStatusResolver.Resolve(
            assignment.Status,
            assignment.PeriodEnd,
            now);

        DateTimeOffset periodStart = currentStatus == TenantSubscriptionStatus.Active
            && assignment.PeriodEnd.HasValue
            && assignment.PeriodEnd.Value > now
                ? assignment.PeriodEnd.Value
                : now;
        DateTimeOffset periodEnd = periodStart.AddMonths(periodMonths);

        invoice.Status = InvoiceStatuses.Paid;
        invoice.PaidAt = now;
        invoice.Actor = request.Actor.Trim();
        invoice.Comment = request.Comment;
        invoice.UpdatedAt = now;

        assignment.PlanId = plan.Id;
        assignment.Plan = plan;
        assignment.Source = PlanAssignmentSources.Paid;
        assignment.Status = TenantSubscriptionStatus.Active.ToString();
        assignment.PeriodStart = periodStart;
        assignment.PeriodEnd = periodEnd;
        assignment.UpdatedAt = now;

        _auditRepository.Add(new BillingAuditLog
        {
            Id = EntityId.New(),
            TenantId = invoice.TenantId,
            OccurredAt = now,
            ActorType = "BackOffice",
            Actor = request.Actor.Trim(),
            Action = "invoice.payment_confirmed",
            EntityType = "Invoice",
            EntityId = invoice.Id,
            Details = JsonSerializer.Serialize(new
            {
                invoice.Number,
                planCode = plan.Code,
                periodStart,
                periodEnd,
                invoice.Amount,
                request.Comment,
            }),
        });

        await _invoiceRepository.SaveChangesAsync(cancellationToken);

        return BillingResponseMapper.ToInvoiceResponse(invoice, now);
    }
}
