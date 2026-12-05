namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// A single-use token for a user-level flow. Raw tokens are never stored: only the SHA-256 hex
/// of the token is kept, so a leaked database row cannot be turned back into a working link.
/// The entity is deliberately not tenant-scoped: both flows are anonymous and run without a
/// tenant context.
/// </summary>
public class UserToken
{
    /// <summary>
    /// Gets or sets the primary key.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the owning user identifier.
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets what the token authorises.
    /// </summary>
    public UserTokenPurpose Purpose { get; set; }

    /// <summary>
    /// Gets or sets the lower-case hex SHA-256 of the presented token.
    /// </summary>
    public string TokenHash { get; set; } = default!;

    /// <summary>
    /// Gets or sets the issue instant.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the instant after which the token is refused.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// Gets or sets the instant the token was used or superseded, if it was.
    /// </summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    /// <summary>
    /// Gets or sets the navigation property: the owning user.
    /// </summary>
    public User User { get; set; } = default!;

    /// <summary>
    /// Gets a value indicating whether the token has already been used or superseded.
    /// </summary>
    public bool IsConsumed => ConsumedAt is not null;

    /// <summary>
    /// Returns whether the token has passed its expiry instant.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the token is expired.</returns>
    public bool IsExpired(DateTimeOffset now)
    {
        return ExpiresAt <= now;
    }

    /// <summary>
    /// Returns whether the token can still be used: neither consumed nor expired.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the token is still usable.</returns>
    public bool IsActive(DateTimeOffset now)
    {
        return !IsConsumed && !IsExpired(now);
    }

    /// <summary>
    /// Returns whether the token was issued for the given purpose.
    /// </summary>
    /// <param name="purpose">Expected purpose.</param>
    /// <returns><see langword="true"/> when the purposes match.</returns>
    public bool IsFor(UserTokenPurpose purpose)
    {
        return Purpose == purpose;
    }

    /// <summary>
    /// Returns whether the token was issued less than the given window ago.
    /// Used for resend cooldowns, where the window comes from configuration.
    /// </summary>
    /// <param name="window">Cooldown window.</param>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the token is still inside the window.</returns>
    public bool WasIssuedWithin(TimeSpan window, DateTimeOffset now)
    {
        return now - CreatedAt < window;
    }

    /// <summary>
    /// Marks the token as used at the given instant.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <exception cref="InvalidOperationException">The token was already consumed.</exception>
    public void Consume(DateTimeOffset now)
    {
        if (ConsumedAt is not null)
        {
            throw new InvalidOperationException("Token is already consumed.");
        }

        ConsumedAt = now;
    }
}
