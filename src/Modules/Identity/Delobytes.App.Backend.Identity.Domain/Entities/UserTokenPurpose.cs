namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// What a single-use user token authorises. One table holds every purpose; the purpose column
/// keeps them apart so a confirmation token can never be replayed as a password-reset token.
/// </summary>
public enum UserTokenPurpose
{
    /// <summary>Confirms ownership of the account email address.</summary>
    EmailConfirmation = 0,

    /// <summary>Allows setting a new password.</summary>
    PasswordReset = 1
}
