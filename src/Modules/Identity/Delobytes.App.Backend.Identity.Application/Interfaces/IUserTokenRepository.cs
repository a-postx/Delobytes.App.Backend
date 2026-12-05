using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Repository for single-use user tokens.
/// </summary>
public interface IUserTokenRepository
{
    /// <summary>
    /// Finds a token by its stored hash, including the owning user.
    /// </summary>
    /// <param name="tokenHash">Lower-case hex SHA-256 of the presented token.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The token with its user, or <see langword="null"/>.</returns>
    public Task<UserToken?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>
    /// Returns every unconsumed token of the user for the given purpose.
    /// </summary>
    /// <param name="userId">Owner identifier.</param>
    /// <param name="purpose">Token purpose.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Active tokens; empty when there are none.</returns>
    public Task<IReadOnlyList<UserToken>> GetActiveAsync(
        Guid userId,
        UserTokenPurpose purpose,
        CancellationToken cancellationToken);

    /// <summary>
    /// Adds a new token.
    /// </summary>
    /// <param name="token">Token to add.</param>
    public void Add(UserToken token);

    /// <summary>
    /// Persists all pending changes.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of affected rows.</returns>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
