using Delobytes.App.Backend.Billing.Application.Models;

namespace Delobytes.App.Backend.Billing.Application.Queries;

/// <summary>
/// Returns the plan and effective limits of the current tenant.
/// </summary>
public class GetTenantPlanQuery : MediatR.IRequest<GetTenantPlanResponse>
{
}
