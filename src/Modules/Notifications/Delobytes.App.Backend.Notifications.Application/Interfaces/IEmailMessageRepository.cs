using Delobytes.App.Backend.Notifications.Domain;

namespace Delobytes.App.Backend.Notifications.Application.Interfaces;

/// <summary>
/// Read/write access to the outbox row set used by the dispatcher.
/// </summary>
public interface IEmailMessageRepository
{
    /// <summary>
    /// Claims a batch of due rows and locks them so no other dispatcher instance can pick them up.
    /// </summary>
    /// <param name="batchSize">Maximum number of rows to claim.</param>
    /// <param name="now">Current instant from the system clock.</param>
    /// <param name="stuckTimeout">How old a <see cref="EmailMessageStatus.Sending"/> row must be to be reclaimed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The claimed rows already marked as sending.</returns>
    public Task<IReadOnlyList<EmailMessage>> ClaimBatchAsync(
        int batchSize,
        DateTimeOffset now,
        TimeSpan stuckTimeout,
        CancellationToken cancellationToken);

    /// <summary>
    /// Counts outbox rows waiting to be sent.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of pending messages.</returns>
    public Task<int> CountPendingAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Persists the outcome of a batch.
    /// </summary>
    /// <returns>A task representing the operation.</returns>
    public Task SaveChangesAsync(CancellationToken cancellationToken);
}
