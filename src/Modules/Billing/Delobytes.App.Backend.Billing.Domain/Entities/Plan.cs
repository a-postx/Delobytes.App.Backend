namespace Delobytes.App.Backend.Billing.Domain.Entities;

/// <summary>
/// A tenant plan with its resource limits and B2B price. A <c>null</c> volume limit means unlimited.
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

    /// <summary>
    /// Gets or sets the plan price per billing period in rubles.
    /// </summary>
    public decimal Price { get; set; }

    public string Currency { get; set; } = "RUB";

    public int BillingPeriodMonths { get; set; } = 1;

    public int? MaxConnections { get; set; }

    public int? MaxUsers { get; set; }

    public int? MaxSkus { get; set; }

    public int? MaxOrdersPerPeriod { get; set; }

    public int MaxBackgroundJobsParallelism { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
