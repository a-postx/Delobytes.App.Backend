namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// One refresh token issued in a session's rotation chain. The raw token is never stored; only
/// its SHA-256 hash is kept. A consumed token that is presented again signals reuse.
/// </summary>
public class UserRefreshToken
{
    public Guid Id { get; set; }

    public Guid SessionId { get; set; }

    /// <summary>
    /// Gets or sets the lower-case hex SHA-256 of the presented refresh token.
    /// </summary>
    public string TokenHash { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public UserSession Session { get; set; } = default!;

    /// <summary>
    /// Returns whether the token has already been rotated or invalidated.
    /// </summary>
    public bool IsConsumed => ConsumedAt is not null;

    /// <summary>
    /// Returns whether the token is still usable: neither consumed nor expired.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the token can still be exchanged.</returns>
    public bool IsActive(DateTimeOffset now)
    {
        return ConsumedAt is null && ExpiresAt > now;
    }

    /// <summary>
    /// Marks the token as consumed at the given instant.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <exception cref="InvalidOperationException">The token was already consumed.</exception>
    public void Consume(DateTimeOffset now)
    {
        if (ConsumedAt is not null)
        {
            throw new InvalidOperationException("Refresh token is already consumed.");
        }

        ConsumedAt = now;
    }
}
