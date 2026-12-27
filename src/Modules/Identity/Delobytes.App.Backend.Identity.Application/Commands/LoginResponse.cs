using System.Text.Json.Serialization;

namespace Delobytes.App.Backend.Identity.Application.Commands;

/// <summary>
/// Response from login command.
/// </summary>
public class LoginResponse
{
    /// <summary>
    /// Gets or sets the JWT access token.
    /// </summary>
    public string AccessToken { get; set; } = default!;

    /// <summary>
    /// Gets or sets the raw refresh token, placed in an HttpOnly cookie and never serialized.
    /// </summary>
    [JsonIgnore]
    public string? RefreshToken { get; set; }

    /// <summary>
    /// Gets or sets the refresh token expiry placed on the cookie.
    /// </summary>
    [JsonIgnore]
    public DateTimeOffset? RefreshTokenExpiresAt { get; set; }

    /// <summary>
    /// Gets or sets the session identifier bound to the access token.
    /// </summary>
    [JsonIgnore]
    public Guid? SessionId { get; set; }

    public Guid UserId { get; set; }

    public Guid? TenantId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user needs to set up a tenant.
    /// </summary>
    public bool RequiresTenantSetup { get; set; }
}
