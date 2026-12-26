namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// A single-use ticket that carries the authenticated user from the server-side OAuth callback
/// to the short exchange call that issues the JWT, so the token never appears in a URL.
/// Only the SHA-256 hex of the ticket is stored. Deliberately not tenant-scoped.
/// </summary>
public class OAuthLoginTicket
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>
    /// Gets or sets the lower-case hex SHA-256 of the presented ticket.
    /// </summary>
    public string TicketHash { get; set; } = default!;

    /// <summary>
    /// Gets or sets the lower-case hex SHA-256 of the browser-binding cookie value that completed
    /// the provider callback. The ticket can only be exchanged by the same browser.
    /// </summary>
    public string BindingHash { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public bool IsConsumed => ConsumedAt is not null;

    /// <summary>
    /// Returns whether the ticket has passed its expiry instant.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the ticket is expired.</returns>
    public bool IsExpired(DateTimeOffset now)
    {
        return ExpiresAt <= now;
    }

    /// <summary>
    /// Returns whether the ticket can still be consumed.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <returns><see langword="true"/> when the ticket is still usable.</returns>
    public bool IsActive(DateTimeOffset now)
    {
        return !IsConsumed && !IsExpired(now);
    }

    /// <summary>
    /// Marks the ticket as consumed at the given instant.
    /// </summary>
    /// <param name="now">Current instant.</param>
    /// <exception cref="InvalidOperationException">The ticket was already consumed.</exception>
    public void Consume(DateTimeOffset now)
    {
        if (ConsumedAt is not null)
        {
            throw new InvalidOperationException("OAuth login ticket is already consumed.");
        }

        ConsumedAt = now;
    }
}
