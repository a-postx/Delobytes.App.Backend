namespace Delobytes.App.Backend.Billing.Domain.Entities;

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
