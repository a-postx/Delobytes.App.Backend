using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Infrastructure.Services;

/// <summary>
/// Resolves the current tenant's effective plan limits and subscription state.
/// </summary>
public sealed class TenantEntitlementsProvider : ITenantEntitlementsProvider
{
    private readonly ITenantContext _tenantContext;
    private readonly ITenantPlanStore _planStore;
    private readonly IPlanRepository _planRepository;
    private readonly BillingOptions _options;
    private readonly TimeProvider _timeProvider;

    public TenantEntitlementsProvider(
        ITenantContext tenantContext,
        ITenantPlanStore planStore,
        IPlanRepository planRepository,
        IOptions<BillingOptions> options,
        TimeProvider timeProvider)
    {
        _tenantContext = tenantContext;
        _planStore = planStore;
        _planRepository = planRepository;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public Task<TenantEntitlements> GetAsync(CancellationToken cancellationToken)
    {
        Guid tenantId = _tenantContext.TenantId
            ?? throw new UnauthorizedAccessException("Пользователь не аутентифицирован.");

        return GetForTenantAsync(tenantId, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<TenantEntitlements> GetForTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        TenantPlanAssignment? assignment = await _planStore.FindAssignmentAsync(tenantId, cancellationToken);
        Plan? plan;
        string source;
        DateTimeOffset assignedAt;
        TenantSubscriptionStatus effectiveStatus;
        DateTimeOffset? periodStart;
        DateTimeOffset? periodEnd;

        if (assignment is not null)
        {
            plan = assignment.Plan;
            source = assignment.Source;
            assignedAt = assignment.AssignedAt;
            effectiveStatus = SubscriptionStatusResolver.Resolve(
                assignment.Status,
                assignment.PeriodEnd,
                now);
            periodStart = assignment.PeriodStart;
            periodEnd = assignment.PeriodEnd;
        }
        else
        {
            string fallbackCode = _options.FreePlan.Code;
            plan = await _planRepository.FindByCodeAsync(fallbackCode, cancellationToken)
                ?? throw new InvalidOperationException($"Free billing plan '{fallbackCode}' is not seeded.");
            source = PlanAssignmentSources.Default;
            assignedAt = default;
            effectiveStatus = TenantSubscriptionStatus.Active;
            periodStart = null;
            periodEnd = null;
        }

        TenantEntitlementOverride? entitlementOverride =
            await _planStore.FindOverrideAsync(tenantId, cancellationToken);

        return new TenantEntitlements
        {
            TenantId = tenantId,
            PlanCode = plan.Code,
            PlanName = plan.Name,
            PlanIsPublic = plan.IsPublic,
            PlanPrice = plan.Price,
            PlanCurrency = plan.Currency,
            PlanBillingPeriodMonths = plan.BillingPeriodMonths > 0 ? plan.BillingPeriodMonths : 1,
            AssignmentSource = source,
            AssignedAt = assignedAt,
            Status = effectiveStatus,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            MaxConnections = entitlementOverride?.MaxConnections ?? plan.MaxConnections,
            MaxUsers = entitlementOverride?.MaxUsers ?? plan.MaxUsers,
            MaxSkus = entitlementOverride?.MaxSkus ?? plan.MaxSkus,
            MaxOrdersPerPeriod = entitlementOverride?.MaxOrdersPerPeriod ?? plan.MaxOrdersPerPeriod,
            MaxBackgroundJobsParallelism = entitlementOverride?.MaxBackgroundJobsParallelism
                ?? plan.MaxBackgroundJobsParallelism,
        };
    }
}
