using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Application.Services;

/// <summary>
/// Issues a single-use token: supersedes every live token of the same purpose, so only the newest
/// link works, and returns both the entity and the raw value that goes into the email.
/// </summary>
public static class UserTokenIssuance
{
    /// <summary>
    /// Supersedes the live tokens of the user and purpose and creates a new one.
    /// The caller persists the change; nothing is saved here.
    /// </summary>
    /// <param name="repository">Token repository.</param>
    /// <param name="hasher">Token generator and hasher.</param>
    /// <param name="userId">Owner identifier.</param>
    /// <param name="purpose">Token purpose.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="lifetime">How long the token stays valid.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored entity and the raw token for the link.</returns>
    public static async Task<IssuedUserToken> IssueAsync(
        IUserTokenRepository repository,
        IUserTokenHasher hasher,
        Guid userId,
        UserTokenPurpose purpose,
        DateTimeOffset now,
        TimeSpan lifetime,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<UserToken> active = await repository.GetActiveAsync(userId, purpose, cancellationToken);

        foreach (UserToken previous in active)
        {
            previous.Consume(now);
        }

        string rawToken = hasher.Generate();

        UserToken token = new UserToken
        {
            Id = EntityId.New(),
            UserId = userId,
            Purpose = purpose,
            TokenHash = hasher.Hash(rawToken),
            CreatedAt = now,
            ExpiresAt = now.Add(lifetime),
        };

        repository.Add(token);

        return new IssuedUserToken(token, rawToken);
    }
}

/// <summary>
/// A newly issued token together with the raw value that is only ever placed in the email link.
/// </summary>
/// <param name="Token">The stored entity.</param>
/// <param name="RawToken">The raw token presented to the user.</param>
public sealed record IssuedUserToken(UserToken Token, string RawToken);
