using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Domain;
using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Billing.Infrastructure.Services;

/// <summary>
/// Resolves the current tenant's effective plan limits as plan limits plus a possible override.
/// </summary>
public sealed class TenantEntitlementsProvider : ITenantEntitlementsProvider
{
    private readonly ITenantContext _tenantContext;
    private readonly ITenantPlanStore _planStore;
    private readonly IPlanRepository _planRepository;
    private readonly BillingOptions _options;

    public TenantEntitlementsProvider(
        ITenantContext tenantContext,
        ITenantPlanStore planStore,
        IPlanRepository planRepository,
        IOptions<BillingOptions> options)
    {
        _tenantContext = tenantContext;
        _planStore = planStore;
        _planRepository = planRepository;
        _options = options.Value;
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
        TenantPlanAssignment? assignment = await _planStore.FindAssignmentAsync(tenantId, cancellationToken);
        Plan? plan;
        string source;
        DateTimeOffset assignedAt;

        if (assignment is not null)
        {
            plan = assignment.Plan;
            source = assignment.Source;
            assignedAt = assignment.AssignedAt;
        }
        else
        {
            plan = await _planRepository.FindByCodeAsync(_options.DefaultPlanCode, cancellationToken)
                ?? throw new InvalidOperationException(
                    $"Default billing plan '{_options.DefaultPlanCode}' is not seeded.");
            source = PlanAssignmentSources.Default;
            assignedAt = default;
        }

        TenantEntitlementOverride? entitlementOverride =
            await _planStore.FindOverrideAsync(tenantId, cancellationToken);

        return new TenantEntitlements
        {
            TenantId = tenantId,
            PlanCode = plan.Code,
            PlanName = plan.Name,
            PlanIsPublic = plan.IsPublic,
            AssignmentSource = source,
            AssignedAt = assignedAt,
            MaxConnections = entitlementOverride?.MaxConnections ?? plan.MaxConnections,
            MaxUsers = entitlementOverride?.MaxUsers ?? plan.MaxUsers,
            MaxSkus = entitlementOverride?.MaxSkus ?? plan.MaxSkus,
            MaxOrdersPerPeriod = entitlementOverride?.MaxOrdersPerPeriod ?? plan.MaxOrdersPerPeriod,
            MaxBackgroundJobsParallelism = entitlementOverride?.MaxBackgroundJobsParallelism
                ?? plan.MaxBackgroundJobsParallelism,
        };
    }
}
