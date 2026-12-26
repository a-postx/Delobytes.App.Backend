using Delobytes.App.Backend.Identity.Application.Models;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Short-lived cache of user and tenant authorization state, so token validation does not
/// hit the database on every authenticated request.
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
    /// Drops every cached value for a user across all tenants.
    /// </summary>
    public void InvalidateUser(Guid userId);
}
