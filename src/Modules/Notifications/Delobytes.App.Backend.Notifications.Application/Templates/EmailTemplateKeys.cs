using Delobytes.App.Backend.Contracts.Notifications;

namespace Delobytes.App.Backend.Notifications.Application.Templates;

/// <summary>
/// Stable template keys persisted on the outbox row and used as the provider tag. They are derived
/// from the business purpose, so callers select a template by <see cref="EmailPurpose"/>, never by
/// string.
/// </summary>
public static class EmailTemplateKeys
{
    /// <summary>Confirmation email for a newly registered address.</summary>
    public const string EmailConfirmation = "auth.email_confirmation";

    /// <summary>Password reset email.</summary>
    public const string PasswordReset = "auth.password_reset";

    /// <summary>Operational alert for a tenant.</summary>
    public const string TenantAlert = "tenant.alert";

    /// <summary>
    /// Maps a purpose to the key that the outbox stores and the provider log groups by.
    /// </summary>
    /// <param name="purpose">The business purpose.</param>
    /// <returns>The stable template key.</returns>
    public static string ForPurpose(EmailPurpose purpose)
    {
        return purpose switch
        {
            EmailPurpose.EmailConfirmation => EmailConfirmation,
            EmailPurpose.PasswordReset => PasswordReset,
            EmailPurpose.TenantAlert => TenantAlert,
            _ => throw new ArgumentOutOfRangeException(
                nameof(purpose),
                purpose,
                "No template key is defined for this purpose."),
        };
    }
}
