using Delobytes.App.Backend.Billing.Application.Models;
using Delobytes.App.Backend.Contracts.Tenancy;
using MediatR;

namespace Delobytes.App.Backend.Billing.Application.Queries;

/// <summary>
/// Aggregates usage values from every registered metric provider.
/// </summary>
public class GetTenantUsageQueryHandler : IRequestHandler<GetTenantUsageQuery, GetTenantUsageResponse>
{
    private readonly ITenantEntitlementsProvider _entitlementsProvider;
    private readonly IReadOnlyList<ITenantUsageProvider> _usageProviders;
    private readonly TimeProvider _timeProvider;

    public GetTenantUsageQueryHandler(
        ITenantEntitlementsProvider entitlementsProvider,
        IEnumerable<ITenantUsageProvider> usageProviders,
        TimeProvider timeProvider)
    {
        _entitlementsProvider = entitlementsProvider;
        _usageProviders = usageProviders.ToList();
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<GetTenantUsageResponse> Handle(GetTenantUsageQuery request, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset periodStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset periodEnd = periodStart.AddMonths(1);
        TenantUsagePeriod period = new TenantUsagePeriod(periodStart, periodEnd);

        TenantEntitlements entitlements = await _entitlementsProvider.GetAsync(cancellationToken);

        Dictionary<TenantUsageMetric, long> values = new Dictionary<TenantUsageMetric, long>();

        foreach (ITenantUsageProvider provider in _usageProviders)
        {
            values[provider.Metric] = await provider.GetUsageAsync(period, cancellationToken);
        }

        return new GetTenantUsageResponse
        {
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            Connections = BuildMetric(values.GetValueOrDefault(TenantUsageMetric.Connections), entitlements.MaxConnections),
            Users = BuildMetric(values.GetValueOrDefault(TenantUsageMetric.Users), entitlements.MaxUsers),
            Skus = BuildMetric(values.GetValueOrDefault(TenantUsageMetric.Skus), entitlements.MaxSkus),
            Orders = BuildMetric(values.GetValueOrDefault(TenantUsageMetric.Orders), entitlements.MaxOrdersPerPeriod),
        };
    }

    private static TenantUsageMetricResponse BuildMetric(long used, int? limit)
    {
        return new TenantUsageMetricResponse
        {
            Used = used,
            Limit = limit,
            IsOverLimit = limit.HasValue && used > limit.Value,
        };
    }
}
