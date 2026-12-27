using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Billing.Domain.Entities;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Queries;

/// <summary>
/// Returns the public catalog of purchasable plans.
/// </summary>
public class GetBillingPlansQuery : IRequest<GetBillingPlansResponse>
{
}

/// <summary>
/// Handles <see cref="GetBillingPlansQuery"/>.
/// </summary>
public class GetBillingPlansQueryHandler : IRequestHandler<GetBillingPlansQuery, GetBillingPlansResponse>
{
    private readonly IPlanRepository _planRepository;

    public GetBillingPlansQueryHandler(IPlanRepository planRepository)
    {
        _planRepository = planRepository;
    }

    /// <inheritdoc/>
    public async Task<GetBillingPlansResponse> Handle(GetBillingPlansQuery request, CancellationToken cancellationToken)
    {
        IReadOnlyList<Plan> plans = await _planRepository.GetPublicPaidPlansAsync(cancellationToken);

        return new GetBillingPlansResponse
        {
            Items = plans.Select(plan => new BillingPlanCatalogItemResponse
            {
                Code = plan.Code,
                Name = plan.Name,
                Description = plan.Description,
                Price = plan.Price,
                Currency = plan.Currency,
                BillingPeriodMonths = plan.BillingPeriodMonths,
                Limits = new TenantPlanLimitsResponse
                {
                    MaxConnections = plan.MaxConnections,
                    MaxUsers = plan.MaxUsers,
                    MaxSkus = plan.MaxSkus,
                    MaxOrdersPerPeriod = plan.MaxOrdersPerPeriod,
                    MaxBackgroundJobsParallelism = plan.MaxBackgroundJobsParallelism,
                },
            }).ToList(),
        };
    }
}
