using Delobytes.App.Backend.Identity.Domain.Entities;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Persists the short-lived server-side records of the OAuth login handshake and consumes each
/// of them exactly once.
/// </summary>
public interface IOAuthLoginRepository
{
    /// <summary>
    /// Adds a pending authorization state.
    /// </summary>
    /// <param name="state">State to add.</param>
    public void AddState(OAuthAuthorizationState state);

    /// <summary>
    /// Adds a one-time login ticket.
    /// </summary>
    /// <param name="ticket">Ticket to add.</param>
    public void AddTicket(OAuthLoginTicket ticket);

    /// <summary>
    /// Atomically consumes an active state matching the hash, the browser-binding hash and the
    /// provider. A mismatch, expiry or prior use leaves the state untouched and returns
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="stateHash">Lower-case hex SHA-256 of the presented state.</param>
    /// <param name="bindingHash">Lower-case hex SHA-256 of the browser-binding cookie value.</param>
    /// <param name="provider">Provider kind stored when the login was started.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The consumed state, or <see langword="null"/> when it is missing, expired, already used
    /// or does not match the browser or provider.
    /// </returns>
    public Task<OAuthAuthorizationState?> ConsumeStateAsync(
        string stateHash,
        string bindingHash,
        string provider,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Atomically consumes an active ticket matching the hash and the browser-binding hash.
    /// </summary>
    /// <param name="ticketHash">Lower-case hex SHA-256 of the presented ticket.</param>
    /// <param name="bindingHash">Lower-case hex SHA-256 of the browser-binding cookie value.</param>
    /// <param name="now">Current instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The consumed ticket, or <see langword="null"/> when it is missing, expired, already used
    /// or belongs to another browser.
    /// </returns>
    public Task<OAuthLoginTicket?> ConsumeTicketAsync(
        string ticketHash,
        string bindingHash,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Persists all pending changes.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of affected rows.</returns>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Deletes authorization states and login tickets whose expiry is earlier than the cutoff.
    /// </summary>
    /// <param name="threshold">Expiry cutoff; rows with <c>ExpiresAt</c> before it are removed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Total number of deleted rows.</returns>
    public Task<int> DeleteExpiredBeforeAsync(DateTimeOffset threshold, CancellationToken cancellationToken);
}
