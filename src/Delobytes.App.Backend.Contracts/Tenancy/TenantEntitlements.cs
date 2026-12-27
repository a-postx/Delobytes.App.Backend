namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Effective plan limits and subscription state of a tenant. A <c>null</c> volume limit means unlimited.
/// </summary>
public sealed class TenantEntitlements
{
    public Guid TenantId { get; init; }

    public string PlanCode { get; init; } = default!;

    public string PlanName { get; init; } = default!;

    public bool PlanIsPublic { get; init; }

    public decimal PlanPrice { get; init; }

    public string PlanCurrency { get; init; } = "RUB";

    public int PlanBillingPeriodMonths { get; init; } = 1;

    public string AssignmentSource { get; init; } = default!;

    public DateTimeOffset AssignedAt { get; init; }

    public TenantSubscriptionStatus Status { get; init; }

    public DateTimeOffset? PeriodStart { get; init; }

    public DateTimeOffset? PeriodEnd { get; init; }

    public int? MaxConnections { get; init; }

    public int? MaxUsers { get; init; }

    public int? MaxSkus { get; init; }

    public int? MaxOrdersPerPeriod { get; init; }

    public int MaxBackgroundJobsParallelism { get; init; }

    /// <summary>
    /// Gets a value indicating whether the tenant may run imports and invite users.
    /// </summary>
    public bool HasServiceAccess => Status == TenantSubscriptionStatus.Active;
}
