namespace Delobytes.App.Backend.Contracts.Notifications;

/// <summary>
/// Enqueues transactional email.
/// </summary>
public interface IEmailOutbox
{
    /// <summary>
    /// Persists the request as a pending outbox row.
    /// </summary>
    /// <param name="request">The email to enqueue.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the operation.</returns>
    public Task EnqueueAsync(EmailRequest request, CancellationToken cancellationToken);
}
