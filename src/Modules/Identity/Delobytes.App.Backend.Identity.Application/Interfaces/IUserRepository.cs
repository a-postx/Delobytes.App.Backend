using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Repository interface for User aggregate.
/// </summary>
public interface IUserRepository
{
    /// <summary>
    /// Finds a user by external provider identifier.
    /// </summary>
    public Task<User?> FindByExternalIdAsync(string externalId, string identityProvider, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a user by email and identity provider.
    /// </summary>
    public Task<User?> FindByEmailAsync(string email, string identityProvider, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a user by email (any identity provider).
    /// </summary>
    public Task<User?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a user by primary key.
    /// </summary>
    public Task<User?> FindByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Loads the user's token facts and, when a tenant is given, the current active membership
    /// and tenant state in one query for token validation. Returns null when the user does not exist.
    /// </summary>
    public Task<UserAuthorizationSnapshot?> FindAuthorizationSnapshotAsync(
        Guid userId,
        Guid? tenantId,
        CancellationToken cancellationToken);

    public void Add(User user);

    /// <summary>
    /// Persists all pending changes.
    /// </summary>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
