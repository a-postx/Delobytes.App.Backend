using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Contracts.Tenancy;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Queries;

/// <summary>
/// Returns the effective entitlements of the current tenant as a plan descriptor.
/// </summary>
public class GetTenantPlanQueryHandler : IRequestHandler<GetTenantPlanQuery, GetTenantPlanResponse>
{
    private readonly ITenantEntitlementsProvider _entitlementsProvider;

    public GetTenantPlanQueryHandler(ITenantEntitlementsProvider entitlementsProvider)
    {
        _entitlementsProvider = entitlementsProvider;
    }

    /// <inheritdoc/>
    public async Task<GetTenantPlanResponse> Handle(GetTenantPlanQuery request, CancellationToken cancellationToken)
    {
        TenantEntitlements entitlements = await _entitlementsProvider.GetAsync(cancellationToken);

        return new GetTenantPlanResponse
        {
            PlanCode = entitlements.PlanCode,
            PlanName = entitlements.PlanName,
            PlanIsPublic = entitlements.PlanIsPublic,
            AssignmentSource = entitlements.AssignmentSource,
            AssignedAt = entitlements.AssignedAt,
            Limits = new TenantPlanLimitsResponse
            {
                MaxConnections = entitlements.MaxConnections,
                MaxUsers = entitlements.MaxUsers,
                MaxSkus = entitlements.MaxSkus,
                MaxOrdersPerPeriod = entitlements.MaxOrdersPerPeriod,
                MaxBackgroundJobsParallelism = entitlements.MaxBackgroundJobsParallelism,
            },
        };
    }
}
