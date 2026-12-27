namespace Delobytes.App.Backend.Billing.Domain.Entities;

/// <summary>
/// Audit trail of billing operations.
/// </summary>
public class BillingAuditLog
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>
    /// Gets or sets the actor kind: <c>TenantUser</c> or <c>BackOffice</c>.
    /// </summary>
    public string ActorType { get; set; } = default!;

    public string Actor { get; set; } = default!;

    public string Action { get; set; } = default!;

    public string EntityType { get; set; } = default!;

    public Guid? EntityId { get; set; }

    public string? Details { get; set; }
}
