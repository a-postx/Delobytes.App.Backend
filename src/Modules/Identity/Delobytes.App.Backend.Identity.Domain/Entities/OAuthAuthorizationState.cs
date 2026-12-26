namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// A pending OAuth 2.0 authorization-code flow started by the backend. The raw state and
/// browser-binding tokens are never stored: only their SHA-256 hex hashes are kept. The PKCE
/// code verifier is held here between the redirect to the provider and the callback.
/// Deliberately not tenant-scoped: login happens before a tenant context exists.
/// </summary>
public class OAuthAuthorizationState
{
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the lower-case hex SHA-256 of the state value sent to the provider.
    /// </summary>
    public string StateHash { get; set; } = default!;

    /// <summary>
    /// Gets or sets the provider kind name (for example, Yandex or Google).
    /// </summary>
    public string Provider { get; set; } = default!;

    /// <summary>
    /// Gets or sets the server-configured redirect URI registered with the provider.
    /// </summary>
    public string RedirectUri { get; set; } = default!;

    /// <summary>
    /// Gets or sets the PKCE code verifier for this authorization request.
    /// </summary>
    public string CodeVerifier { get; set; } = default!;

    /// <summary>
    /// Gets or sets the lower-case hex SHA-256 of the HttpOnly browser-binding cookie value.
    /// </summary>
    public string BindingHash { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public bool IsConsumed => ConsumedAt is not null;

    /// <summary>
    /// Returns whether the state has passed its expiry instant.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the state is expired.</returns>
    public bool IsExpired(DateTimeOffset now)
    {
        return ExpiresAt <= now;
    }

    /// <summary>
    /// Returns whether the state can still be consumed.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the state is still usable.</returns>
    public bool IsActive(DateTimeOffset now)
    {
        return !IsConsumed && !IsExpired(now);
    }

    /// <summary>
    /// Marks the state as consumed at the given instant.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <exception cref="InvalidOperationException">The state was already consumed.</exception>
    public void Consume(DateTimeOffset now)
    {
        if (ConsumedAt is not null)
        {
            throw new InvalidOperationException("OAuth state is already consumed.");
        }

        ConsumedAt = now;
    }
}
