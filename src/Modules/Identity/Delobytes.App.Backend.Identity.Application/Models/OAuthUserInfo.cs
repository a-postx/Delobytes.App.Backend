namespace Delobytes.App.Backend.Identity.Application.Models;

/// <summary>
/// Provider-independent user profile obtained from an external identity provider.
/// </summary>
public class OAuthUserInfo
{
    /// <summary>
    /// Gets or sets the provider's unique user identifier.
    /// </summary>
    public string ExternalId { get; set; } = default!;

    /// <summary>
    /// Gets or sets the user's email address as reported by the provider.
    /// </summary>
    public string Email { get; set; } = default!;

    /// <summary>
    /// Gets or sets a value indicating whether the provider confirmed that the user owns the
    /// email address. Google reports it as <c>email_verified</c>; Yandex ID exposes no such
    /// flag, and its provider reports the address as confirmed by product decision.
    /// </summary>
    public bool EmailVerified { get; set; }
}
