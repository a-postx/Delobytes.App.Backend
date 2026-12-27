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
        return BillingResponseMapper.ToPlanResponse(entitlements);
    }
}
