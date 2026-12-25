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

    public Guid UserId { get; set; }

    public Guid? TenantId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the user needs to set up a tenant.
    /// </summary>
    public bool RequiresTenantSetup { get; set; }
}
