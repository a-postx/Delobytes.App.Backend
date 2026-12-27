namespace Delobytes.App.Backend.Billing.Application.Models;

/// <summary>
/// Current tenant plan and its effective limits.
/// </summary>
public sealed class GetTenantPlanResponse
{
    public string PlanCode { get; set; } = default!;

    public string PlanName { get; set; } = default!;

    public bool PlanIsPublic { get; set; }

    public string AssignmentSource { get; set; } = default!;

    public DateTimeOffset AssignedAt { get; set; }

    public TenantPlanLimitsResponse Limits { get; set; } = default!;
}

/// <summary>
/// Effective plan limits of a tenant.
/// </summary>
public sealed class TenantPlanLimitsResponse
{
    public int? MaxConnections { get; set; }

    public int? MaxUsers { get; set; }

    public int? MaxSkus { get; set; }

    public int? MaxOrdersPerPeriod { get; set; }

    public int MaxBackgroundJobsParallelism { get; set; }
}
