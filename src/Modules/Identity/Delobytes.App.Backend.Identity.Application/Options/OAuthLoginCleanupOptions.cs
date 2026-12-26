namespace Delobytes.App.Backend.Identity.Application.Options;

/// <summary>
/// Operational configuration for OAuthLoginCleanupHostedService.
/// </summary>
public class OAuthLoginCleanupOptions
{
    /// <summary>
    /// Days past a state's or ticket's <c>ExpiresAt</c> before the row is deleted. Expired rows
    /// cannot be redeemed anymore; they are kept for incident investigation and then removed.
    /// </summary>
    public int RetentionDays { get; set; } = 14;

    /// <summary>
    /// How often the cleanup sweep runs, in hours.
    /// </summary>
    public int IntervalHours { get; set; } = 24;
}
