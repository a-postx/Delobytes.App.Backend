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
/// Manually suspends a tenant subscription. Suspended tenants cannot run imports or invite users.
/// </summary>
public class SuspendSubscriptionCommand : IRequest<AdminSubscriptionResponse>
{
    public Guid TenantId { get; set; }

    public string Actor { get; set; } = default!;

    public string Reason { get; set; } = default!;
}

/// <summary>
/// Handles <see cref="SuspendSubscriptionCommand"/>.
/// </summary>
public class SuspendSubscriptionCommandHandler : IRequestHandler<SuspendSubscriptionCommand, AdminSubscriptionResponse>
{
    private readonly ITenantPlanStore _tenantPlanStore;
    private readonly IBillingAuditRepository _auditRepository;
    private readonly TimeProvider _timeProvider;

    public SuspendSubscriptionCommandHandler(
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
        SuspendSubscriptionCommand request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Actor) || string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new AppException(ErrorCodes.Common.ValidationFailed, "Укажите исполнителя и причину приостановки.");
        }

        TenantPlanAssignment assignment = await _tenantPlanStore.FindAssignmentAsync(
            request.TenantId,
            cancellationToken) ?? throw new AppException(BillingErrorCodes.SubscriptionNotFound);

        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (assignment.Status == TenantSubscriptionStatus.Suspended.ToString())
        {
            return BillingResponseMapper.ToAdminSubscriptionResponse(assignment, now);
        }

        assignment.Status = TenantSubscriptionStatus.Suspended.ToString();
        assignment.UpdatedAt = now;

        _auditRepository.Add(new BillingAuditLog
        {
            Id = EntityId.New(),
            TenantId = request.TenantId,
            OccurredAt = now,
            ActorType = "BackOffice",
            Actor = request.Actor.Trim(),
            Action = "subscription.suspended",
            EntityType = "TenantSubscription",
            EntityId = assignment.Id,
            Details = JsonSerializer.Serialize(new { request.Reason }),
        });

        await _tenantPlanStore.SaveChangesAsync(cancellationToken);

        return BillingResponseMapper.ToAdminSubscriptionResponse(assignment, now);
    }
}
