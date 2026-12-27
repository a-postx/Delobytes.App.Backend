using System.Text.Json;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Commands;

/// <summary>
/// Cancels an unpaid invoice of the current tenant.
/// </summary>
public class CancelInvoiceCommand : IRequest<InvoiceResponse>, IRequireRole
{
    public Guid InvoiceId { get; set; }

    /// <inheritdoc/>
    public Role[] AllowedRoles => new[] { Role.Administrator };
}

/// <summary>
/// Handles <see cref="CancelInvoiceCommand"/>.
/// </summary>
public class CancelInvoiceCommandHandler : IRequestHandler<CancelInvoiceCommand, InvoiceResponse>
{
    private readonly ITenantContext _tenantContext;
    private readonly IUserContext _userContext;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IBillingAuditRepository _auditRepository;
    private readonly TimeProvider _timeProvider;

    public CancelInvoiceCommandHandler(
        ITenantContext tenantContext,
        IUserContext userContext,
        IInvoiceRepository invoiceRepository,
        IBillingAuditRepository auditRepository,
        TimeProvider timeProvider)
    {
        _tenantContext = tenantContext;
        _userContext = userContext;
        _invoiceRepository = invoiceRepository;
        _auditRepository = auditRepository;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<InvoiceResponse> Handle(CancelInvoiceCommand request, CancellationToken cancellationToken)
    {
        Guid tenantId = _tenantContext.TenantId
            ?? throw new UnauthorizedAccessException("Пользователь не аутентифицирован.");
        Invoice invoice = await _invoiceRepository.FindByIdForTenantAsync(
            request.InvoiceId,
            tenantId,
            cancellationToken) ?? throw new AppException(BillingErrorCodes.InvoiceNotFound);

        if (invoice.Status == InvoiceStatuses.Paid)
        {
            throw new AppException(BillingErrorCodes.InvoiceNotCancelable);
        }

        if (invoice.Status == InvoiceStatuses.Canceled)
        {
            throw new AppException(BillingErrorCodes.InvoiceAlreadyCanceled);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        invoice.Status = InvoiceStatuses.Canceled;
        invoice.CanceledAt = now;
        invoice.UpdatedAt = now;

        _auditRepository.Add(new BillingAuditLog
        {
            Id = EntityId.New(),
            TenantId = tenantId,
            OccurredAt = now,
            ActorType = "TenantUser",
            Actor = _userContext.UserId?.ToString() ?? "unknown",
            Action = "invoice.canceled",
            EntityType = "Invoice",
            EntityId = invoice.Id,
            Details = JsonSerializer.Serialize(new { invoice.Number, invoice.PlanCode }),
        });

        await _invoiceRepository.SaveChangesAsync(cancellationToken);

        return BillingResponseMapper.ToInvoiceResponse(invoice, now);
    }
}
