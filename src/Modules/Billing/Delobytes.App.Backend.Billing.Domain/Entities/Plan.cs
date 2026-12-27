namespace Delobytes.App.Backend.Billing.Domain.Entities;

/// <summary>
/// A tenant plan with its resource limits. A <c>null</c> volume limit means unlimited.
/// </summary>
public class Plan
{
    public Guid Id { get; set; }

    public string Code { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the plan is visible to tenants. The legacy plan is
    /// reserved for tenants that existed before plans were introduced and is not public.
    /// </summary>
    public bool IsPublic { get; set; }

    public int? MaxConnections { get; set; }

    public int? MaxUsers { get; set; }

    public int? MaxSkus { get; set; }

    public int? MaxOrdersPerPeriod { get; set; }

    public int MaxBackgroundJobsParallelism { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Assignment of a plan to a tenant. A tenant has at most one assignment.
/// </summary>
public class TenantPlanAssignment
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid PlanId { get; set; }

    /// <summary>
    /// Gets or sets how the assignment was created: <c>Default</c> or <c>Legacy</c>.
    /// </summary>
    public string Source { get; set; } = default!;

    public DateTimeOffset AssignedAt { get; set; }

    public Plan Plan { get; set; } = default!;
}

/// <summary>
/// Per-tenant limit overrides layered on top of the assigned plan.
/// </summary>
public class TenantEntitlementOverride
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public int? MaxConnections { get; set; }

    public int? MaxUsers { get; set; }

    public int? MaxSkus { get; set; }

    public int? MaxOrdersPerPeriod { get; set; }

    public int? MaxBackgroundJobsParallelism { get; set; }

    public string Reason { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
