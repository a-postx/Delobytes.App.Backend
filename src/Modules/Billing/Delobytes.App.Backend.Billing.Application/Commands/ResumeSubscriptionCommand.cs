using System.Text.Json;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Tenancy;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Commands;

/// <summary>
/// Resumes a manually suspended subscription when its trial or paid period is still active.
/// </summary>
public class ResumeSubscriptionCommand : IRequest<AdminSubscriptionResponse>
{
    public Guid TenantId { get; set; }

    public string Actor { get; set; } = default!;
}

/// <summary>
/// Handles <see cref="ResumeSubscriptionCommand"/>.
/// </summary>
public class ResumeSubscriptionCommandHandler : IRequestHandler<ResumeSubscriptionCommand, AdminSubscriptionResponse>
{
    private readonly ITenantPlanStore _tenantPlanStore;
    private readonly IBillingAuditRepository _auditRepository;
    private readonly TimeProvider _timeProvider;

    public ResumeSubscriptionCommandHandler(
        ITenantPlanStore tenantPlanStore,
        IBillingAuditRepository auditRepository,
        TimeProvider timeProvider)
    {
        _tenantPlanStore = tenantPlanStore;
        _auditRepository = auditRepository;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<AdminSubscriptionResponse> Handle(
        ResumeSubscriptionCommand request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Actor))
        {
            throw new AppException(ErrorCodes.Common.ValidationFailed, "Укажите исполнителя.");
        }

        TenantPlanAssignment assignment = await _tenantPlanStore.FindAssignmentAsync(
            request.TenantId,
            cancellationToken) ?? throw new AppException(BillingErrorCodes.SubscriptionNotFound);

        if (assignment.Status != TenantSubscriptionStatus.Suspended.ToString())
        {
            throw new AppException(BillingErrorCodes.SubscriptionNotSuspended);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (assignment.PeriodEnd.HasValue && assignment.PeriodEnd.Value <= now)
        {
            throw new AppException(BillingErrorCodes.SubscriptionHasNoActivePeriod);
        }

        assignment.Status = TenantSubscriptionStatus.Active.ToString();
        assignment.UpdatedAt = now;

        _auditRepository.Add(new BillingAuditLog
        {
            Id = EntityId.New(),
            TenantId = request.TenantId,
            OccurredAt = now,
            ActorType = "BackOffice",
            Actor = request.Actor.Trim(),
            Action = "subscription.resumed",
            EntityType = "TenantSubscription",
            EntityId = assignment.Id,
            Details = JsonSerializer.Serialize(new { status = assignment.Status }),
        });

        await _tenantPlanStore.SaveChangesAsync(cancellationToken);

        return BillingResponseMapper.ToAdminSubscriptionResponse(assignment, now);
    }
}
