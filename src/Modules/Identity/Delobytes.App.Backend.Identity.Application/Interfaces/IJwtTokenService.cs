using Delobytes.App.Backend.Contracts.Authorization;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Service for generating JWT tokens.
/// </summary>
public interface IJwtTokenService
{
    /// <summary>
    /// Generates a JWT token for the given user and tenant.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="tenantId">Tenant identifier. Can be null for users without tenant (during setup).</param>
    /// <param name="role">User role within the tenant. Can be null for users without tenant.</param>
    /// <returns>JWT token string.</returns>
    public string GenerateToken(Guid userId, Guid? tenantId, Role? role);

    /// <summary>
    /// Generates a JWT token bound to a refresh-token session.
    /// </summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="tenantId">Tenant identifier, or null before a tenant is chosen.</param>
    /// <param name="role">User role within the tenant, or null before a tenant is chosen.</param>
    /// <param name="sessionId">Session identifier emitted as the <c>sid</c> claim, when present.</param>
    /// <returns>JWT token string.</returns>
    public string GenerateToken(Guid userId, Guid? tenantId, Role? role, Guid? sessionId);
}
