namespace Delobytes.App.Backend.Billing.Domain.Entities;

/// <summary>
/// Assignment of a plan and its subscription lifecycle to a tenant. A tenant has at most one record.
/// </summary>
public class TenantPlanAssignment
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public Guid PlanId { get; set; }

    /// <summary>
    /// Gets or sets how the assignment was created: <c>Default</c>, <c>Legacy</c> or <c>Paid</c>.
    /// </summary>
    public string Source { get; set; } = default!;

    public DateTimeOffset AssignedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// Gets or sets the stored subscription status. Effective status also accounts for expired dates.
    /// </summary>
    public string Status { get; set; } = default!;

    public DateTimeOffset? PeriodStart { get; set; }

    public DateTimeOffset? PeriodEnd { get; set; }

    public Plan Plan { get; set; } = default!;
}
