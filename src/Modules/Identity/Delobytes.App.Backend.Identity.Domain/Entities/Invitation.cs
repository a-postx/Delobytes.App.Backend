using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Interfaces;

namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// Represents an invitation to join a tenant.
/// </summary>
public class Invitation : ITenantScoped, IAuditableEntity
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    /// <summary>
    /// Gets or sets the email address of the invitee.
    /// </summary>
    public string Email { get; set; } = default!;

    /// <summary>
    /// Gets or sets the role that will be assigned upon acceptance.
    /// </summary>
    public Role Role { get; set; }

    /// <summary>
    /// Gets or sets the invitation token (unique, used for acceptance link).
    /// </summary>
    public string Token { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? CreatedByUserId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the user who last modified the invitation
    /// (e.g. accepted it). Populated by <c>AuditableEntityInterceptor</c>.
    /// </summary>
    public Guid? UpdatedByUserId { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public bool IsAccepted { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }

    public Guid? AcceptedByUserId { get; set; }

    public Tenant Tenant { get; set; } = default!;
}
