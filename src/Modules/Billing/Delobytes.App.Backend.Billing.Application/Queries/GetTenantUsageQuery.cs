using Delobytes.App.Backend.Billing.Application.Models;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Queries;

/// <summary>
/// Returns current usage of the tenant against the plan limits.
/// </summary>
public class GetTenantUsageQuery : IRequest<GetTenantUsageResponse>
{
}
