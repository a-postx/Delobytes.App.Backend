using Delobytes.App.Backend.Notifications.Application.Interfaces;
using Delobytes.App.Backend.Notifications.Application.Templates;

namespace Delobytes.App.Backend.Notifications.Infrastructure.Messaging;

/// <summary>
/// Stand-in sender used when Notifications are disabled: marks every message as sent without
/// contacting a provider, so local runs and tests stay free of outbound mail.
/// </summary>
public sealed class NoopEmailSender : IEmailSender
{
    /// <inheritdoc/>
    public Task<EmailSendResult> SendAsync(RenderedEmailMessage message, CancellationToken cancellationToken)
    {
        return Task.FromResult(new EmailSendResult(true, "dev-noop", null));
    }
}
