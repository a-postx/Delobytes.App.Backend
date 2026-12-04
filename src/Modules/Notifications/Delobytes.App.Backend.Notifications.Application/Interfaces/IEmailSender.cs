using Delobytes.App.Backend.Notifications.Application.Templates;

namespace Delobytes.App.Backend.Notifications.Application.Interfaces;

/// <summary>
/// Sends a rendered email to the remote provider.
/// </summary>
public interface IEmailSender
{
    /// <summary>
    /// Sends the message and reports whether the provider accepted it.
    /// </summary>
    /// <param name="message">The rendered message.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The provider outcome.</returns>
    public Task<EmailSendResult> SendAsync(RenderedEmailMessage message, CancellationToken cancellationToken);
}
