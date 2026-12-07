using System.Diagnostics.CodeAnalysis;
using Delobytes.App.Backend.Contracts.Notifications;

namespace Delobytes.App.Backend.Notifications.Application.Templates;

/// <summary>
/// Selects the template for an email purpose. The switch covers the whole <see cref="EmailPurpose"/>
/// enum, so a new purpose does not compile its way in without a body.
/// </summary>
public sealed class EmailRenderer
{
    private static readonly EmailConfirmationTemplate Confirmation = new();
    private static readonly PasswordResetTemplate PasswordReset = new();
    private static readonly TenantAlertTemplate TenantAlert = new();

    /// <summary>
    /// Renders the message for the given purpose and stamps its provider tag.
    /// </summary>
    /// <param name="purpose">Business purpose of the message.</param>
    /// <param name="model">Recipient and link data.</param>
    /// <param name="rendered">The rendered message when a template exists for the purpose.</param>
    /// <returns><see langword="true"/> when the purpose has a template; otherwise <see langword="false"/>.</returns>
    public bool TryRender(
        EmailPurpose purpose,
        EmailTemplateModel model,
        [NotNullWhen(true)] out RenderedEmailMessage? rendered)
    {
        rendered = purpose switch
        {
            EmailPurpose.EmailConfirmation => Confirmation.Render(model),
            EmailPurpose.PasswordReset => PasswordReset.Render(model),
            EmailPurpose.TenantAlert => TenantAlert.Render(model),
            _ => null,
        };

        if (rendered is null)
        {
            return false;
        }

        // The tag groups messages in the provider log and is persisted on the outbox row, so it is
        // derived from the purpose here and nowhere else.
        rendered.Tag = EmailTemplateKeys.ForPurpose(purpose);
        return true;
    }
}
