using System.Text.Json;
using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Contracts.Errors;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Commands;

/// <summary>
/// Sets manual per-tenant limit overrides on top of the assigned plan.
/// </summary>
public class SetEntitlementOverrideCommand : IRequest<AdminSubscriptionResponse>
{
    public Guid TenantId { get; set; }

    public int? MaxConnections { get; set; }

    public int? MaxUsers { get; set; }

    public int? MaxSkus { get; set; }

    public int? MaxOrdersPerPeriod { get; set; }

    public int? MaxBackgroundJobsParallelism { get; set; }

    public string Reason { get; set; } = default!;

    public string Actor { get; set; } = default!;
}

/// <summary>
/// Handles <see cref="SetEntitlementOverrideCommand"/>.
/// </summary>
public class SetEntitlementOverrideCommandHandler : IRequestHandler<SetEntitlementOverrideCommand, AdminSubscriptionResponse>
{
    private readonly ITenantPlanStore _tenantPlanStore;
    private readonly IBillingAuditRepository _auditRepository;
    private readonly TimeProvider _timeProvider;

    public SetEntitlementOverrideCommandHandler(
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
        SetEntitlementOverrideCommand request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Actor) || string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new AppException(ErrorCodes.Common.ValidationFailed, "Укажите исполнителя и причину изменения лимитов.");
        }

        TenantPlanAssignment assignment = await _tenantPlanStore.FindAssignmentAsync(
            request.TenantId,
            cancellationToken) ?? throw new AppException(BillingErrorCodes.SubscriptionNotFound);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        TenantEntitlementOverride? entitlementOverride =
            await _tenantPlanStore.FindOverrideAsync(request.TenantId, cancellationToken);

        if (entitlementOverride is null)
        {
            entitlementOverride = new TenantEntitlementOverride
            {
                Id = EntityId.New(),
                TenantId = request.TenantId,
                CreatedAt = now,
            };

            _tenantPlanStore.AddOverride(entitlementOverride);
        }

        entitlementOverride.MaxConnections = request.MaxConnections;
        entitlementOverride.MaxUsers = request.MaxUsers;
        entitlementOverride.MaxSkus = request.MaxSkus;
        entitlementOverride.MaxOrdersPerPeriod = request.MaxOrdersPerPeriod;
        entitlementOverride.MaxBackgroundJobsParallelism = request.MaxBackgroundJobsParallelism;
        entitlementOverride.Reason = request.Reason.Trim();
        entitlementOverride.UpdatedAt = now;

        _auditRepository.Add(new BillingAuditLog
        {
            Id = EntityId.New(),
            TenantId = request.TenantId,
            OccurredAt = now,
            ActorType = "BackOffice",
            Actor = request.Actor.Trim(),
            Action = "entitlement_override.updated",
            EntityType = "TenantEntitlementOverride",
            EntityId = entitlementOverride.Id,
            Details = JsonSerializer.Serialize(new
            {
                request.MaxConnections,
                request.MaxUsers,
                request.MaxSkus,
                request.MaxOrdersPerPeriod,
                request.MaxBackgroundJobsParallelism,
                request.Reason,
            }),
        });

        await _tenantPlanStore.SaveChangesAsync(cancellationToken);

        return BillingResponseMapper.ToAdminSubscriptionResponse(assignment, now);
    }
}
