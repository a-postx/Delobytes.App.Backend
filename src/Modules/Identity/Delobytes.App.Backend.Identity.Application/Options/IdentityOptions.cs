namespace Delobytes.App.Backend.Identity.Application.Options;

/// <summary>
/// Lifetimes and cooldowns of the email confirmation and password reset flows.
/// </summary>
public sealed class IdentityOptions
{
    /// <summary>
    /// Gets or sets how many days after registration an unconfirmed account may still log in.
    /// </summary>
    public int EmailConfirmationGraceDays { get; set; } = 7;

    /// <summary>
    /// Gets or sets the confirmation link lifetime in hours.
    /// </summary>
    public int EmailConfirmationTtlHours { get; set; } = 24;

    /// <summary>
    /// Gets or sets the password reset link lifetime in minutes.
    /// </summary>
    public int PasswordResetTtlMinutes { get; set; } = 60;

    /// <summary>
    /// Gets or sets the minimum interval between two confirmation emails for one account.
    /// </summary>
    public int EmailConfirmationResendCooldownSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the minimum interval between two password reset emails for one account.
    /// </summary>
    public int PasswordResetCooldownSeconds { get; set; } = 60;
}
