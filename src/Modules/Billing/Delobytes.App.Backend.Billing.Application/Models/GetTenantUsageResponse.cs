namespace Delobytes.App.Backend.Billing.Application.Models;

/// <summary>
/// Tenant usage against plan limits for the current UTC calendar month.
/// </summary>
public sealed class GetTenantUsageResponse
{
    public DateTimeOffset PeriodStart { get; set; }

    public DateTimeOffset PeriodEnd { get; set; }

    public TenantUsageMetricResponse Connections { get; set; } = default!;

    public TenantUsageMetricResponse Users { get; set; } = default!;

    public TenantUsageMetricResponse Skus { get; set; } = default!;

    public TenantUsageMetricResponse Orders { get; set; } = default!;
}

/// <summary>
/// One usage metric value and its limit.
/// </summary>
public sealed class TenantUsageMetricResponse
{
    public long Used { get; set; }

    public long? Limit { get; set; }

    public bool IsOverLimit { get; set; }
}
