using Delobytes.App.Backend.Identity.Application.Models;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Short-lived cache of user, tenant and session authorization state, so token validation does
/// not hit the database on every authenticated request. Invalidation is local to the process;
/// other instances keep cached entries until the configured TTL expires.
/// </summary>
public interface IUserAuthorizationCache
{
    /// <summary>
    /// Tries to get the cached authorization snapshot for a user and, optionally, a tenant.
    /// A cached <see langword="null"/> means the user does not exist.
    /// </summary>
    public bool TryGet(Guid userId, Guid? tenantId, out UserAuthorizationSnapshot? snapshot);

    /// <summary>
    /// Stores the authorization snapshot for a user and, optionally, a tenant for the cache lifetime.
    /// </summary>
    public void Set(Guid userId, Guid? tenantId, UserAuthorizationSnapshot? snapshot);

    /// <summary>
    /// Drops the cached value for a user in one tenant, forcing the next lookup to read the database.
    /// </summary>
    public void Invalidate(Guid userId, Guid? tenantId);

    /// <summary>
    /// Drops every cached value for a user across all tenants and sessions.
    /// </summary>
    public void InvalidateUser(Guid userId);

    /// <summary>
    /// Tries to get the cached validation snapshot for a user session.
    /// A cached <see langword="null"/> means the session is inactive, expired or absent.
    /// </summary>
    public bool TryGetSession(Guid sessionId, Guid userId, out SessionValidationSnapshot? snapshot);

    /// <summary>
    /// Stores the validation snapshot for a user session for the cache lifetime.
    /// </summary>
    public void SetSession(Guid sessionId, Guid userId, SessionValidationSnapshot? snapshot);

    /// <summary>
    /// Drops the cached value for one session.
    /// </summary>
    public void InvalidateSession(Guid sessionId, Guid userId);

    /// <summary>
    /// Drops every cached session value for a user.
    /// </summary>
    public void InvalidateUserSessions(Guid userId);
}
