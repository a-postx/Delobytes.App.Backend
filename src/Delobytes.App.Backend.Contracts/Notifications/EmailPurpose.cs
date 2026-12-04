namespace Delobytes.App.Backend.Contracts.Notifications;

/// <summary>
/// The business purpose an email message is sent for.
/// </summary>
public enum EmailPurpose
{
    /// <summary>Verifies a newly registered address.</summary>
    EmailConfirmation = 0,

    /// <summary>Resets a forgotten password.</summary>
    PasswordReset = 1
}