using Delobytes.App.Backend.Contracts.Authorization;

namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// Represents the many-to-many relationship between User and Tenant with an associated Role.
/// </summary>
public class TenantMembership
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public Guid TenantId { get; set; }

    /// <summary>
    /// Gets or sets the user role within this tenant.
    /// </summary>
    public Role Role { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public bool IsActive { get; set; }

    public User User { get; set; } = default!;

    public Tenant Tenant { get; set; } = default!;
}
