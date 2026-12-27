namespace Delobytes.App.Backend.Identity.Application.Options;

/// <summary>
/// Lifetime and cookie settings for refresh-token sessions.
/// </summary>
public sealed class SessionOptions
{
    /// <summary>
    /// Hard upper bound of a session, independent of configuration.
    /// </summary>
    public const int MaxAbsoluteLifetimeDays = 180;
    public const int DefaultMaxActiveSessionsPerUser = 20;
    public const int DefaultMaxNewSessionsPerUser = 10;
    public const int DefaultNewSessionWindowMinutes = 15;

    /// <summary>
    /// Gets or sets how many days a session lives after its last refresh.
    /// </summary>
    public int SlidingLifetimeDays { get; set; } = 30;

    /// <summary>
    /// Gets or sets the absolute session limit in days. Values above 180 are clamped to 180.
    /// </summary>
    public int AbsoluteLifetimeDays { get; set; } = MaxAbsoluteLifetimeDays;

    /// <summary>
    /// Gets or sets the name of the HttpOnly refresh-token cookie.
    /// </summary>
    public string RefreshCookieName { get; set; } = "delobytes_refresh";

    /// <summary>
    /// Gets or sets a value indicating whether the refresh cookie requires HTTPS.
    /// </summary>
    public bool SecureCookies { get; set; } = true;

    /// <summary>
    /// Gets or sets how long a replay of a just-consumed refresh token is treated as a concurrent
    /// refresh instead of theft. Concurrent requests from the same client commonly present the same
    /// cookie before the first rotated cookie reaches the browser.
    /// </summary>
    public int ConcurrentRefreshGraceSeconds { get; set; } = 10;

    /// <summary>
    /// Gets or sets how many days expired or revoked sessions and stale refresh tokens are kept
    /// for diagnostics.
    /// </summary>
    public int CleanupRetentionDays { get; set; } = 30;

    /// <summary>
    /// Gets or sets how long after application start the first cleanup sweep runs, in minutes.
    /// Delaying the first sweep avoids competing with cold caches and startup load.
    /// </summary>
    public int CleanupStartupDelayMinutes { get; set; } = 15;

    /// <summary>
    /// Gets or sets how often the session cleanup sweep runs, in hours.
    /// </summary>
    public int CleanupIntervalHours { get; set; } = 24;

    /// <summary>
    /// Gets or sets how many active sessions a user may keep. Older sessions are revoked on
    /// login when the limit is reached.
    /// </summary>
    public int MaxActiveSessionsPerUser { get; set; } = DefaultMaxActiveSessionsPerUser;

    /// <summary>
    /// Gets or sets how many new sessions a user may create inside the creation window.
    /// </summary>
    public int MaxNewSessionsPerUser { get; set; } = DefaultMaxNewSessionsPerUser;

    /// <summary>
    /// Gets or sets the session-creation throttle window in minutes.
    /// </summary>
    public int NewSessionWindowMinutes { get; set; } = DefaultNewSessionWindowMinutes;

    /// <summary>
    /// Gets the effective active-session limit.
    /// </summary>
    public int EffectiveMaxActiveSessionsPerUser =>
        MaxActiveSessionsPerUser > 0 ? MaxActiveSessionsPerUser : DefaultMaxActiveSessionsPerUser;

    /// <summary>
    /// Gets the effective new-session limit per window.
    /// </summary>
    public int EffectiveMaxNewSessionsPerUser =>
        MaxNewSessionsPerUser > 0 ? MaxNewSessionsPerUser : DefaultMaxNewSessionsPerUser;

    /// <summary>
    /// Gets the effective session-creation throttle window.
    /// </summary>
    public TimeSpan NewSessionWindow => TimeSpan.FromMinutes(
        NewSessionWindowMinutes > 0 ? NewSessionWindowMinutes : DefaultNewSessionWindowMinutes);

    /// <summary>
    /// Gets the effective sliding lifetime.
    /// </summary>
    public TimeSpan SlidingLifetime => TimeSpan.FromDays(SlidingLifetimeDays > 0 ? SlidingLifetimeDays : 30);

    /// <summary>
    /// Gets the effective concurrent-refresh grace period.
    /// </summary>
    public TimeSpan ConcurrentRefreshGrace => TimeSpan.FromSeconds(
        ConcurrentRefreshGraceSeconds >= 0 ? ConcurrentRefreshGraceSeconds : 10);

    /// <summary>
    /// Gets the effective delay before the first cleanup sweep.
    /// </summary>
    public TimeSpan CleanupStartupDelay => TimeSpan.FromMinutes(
        CleanupStartupDelayMinutes >= 0 ? CleanupStartupDelayMinutes : 15);

    /// <summary>
    /// Gets the effective absolute lifetime, never exceeding 180 days.
    /// </summary>
    public TimeSpan AbsoluteLifetime
    {
        get
        {
            int days = AbsoluteLifetimeDays > 0 ? AbsoluteLifetimeDays : MaxAbsoluteLifetimeDays;
            return TimeSpan.FromDays(Math.Min(days, MaxAbsoluteLifetimeDays));
        }
    }
}
