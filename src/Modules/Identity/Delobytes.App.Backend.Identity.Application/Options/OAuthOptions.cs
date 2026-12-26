using Delobytes.App.Backend.Identity.Application.Models;

namespace Delobytes.App.Backend.Identity.Application.Options;

/// <summary>
/// Configuration of the server-side OAuth 2.0 authorization-code flow. Endpoints and scopes
/// have provider-specific defaults; redirect URIs and frontend callback URLs are set per
/// environment and are never accepted from the client.
/// </summary>
public sealed class OAuthOptions
{
    /// <summary>
    /// Gets or sets how long a pending authorization state stays valid.
    /// </summary>
    public int StateTtlMinutes { get; set; } = 10;

    /// <summary>
    /// Gets or sets how long a one-time login ticket stays valid.
    /// </summary>
    public int TicketTtlSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets a value indicating whether the browser-binding cookie requires HTTPS.
    /// </summary>
    public bool SecureCookies { get; set; } = true;

    /// <summary>
    /// Gets or sets the name of the HttpOnly browser-binding cookie.
    /// </summary>
    public string BindingCookieName { get; set; } = "delobytes_oauth_binding";

    /// <summary>
    /// Gets or sets Yandex ID settings.
    /// </summary>
    public OAuthProviderOptions Yandex { get; set; } = new OAuthProviderOptions
    {
        AuthorizeEndpoint = "https://oauth.yandex.ru/authorize",
        TokenEndpoint = "https://oauth.yandex.ru/token",
        UserInfoEndpoint = "https://login.yandex.ru/info?format=json",
        Scope = "login:info login:email",
    };

    /// <summary>
    /// Gets or sets Google settings.
    /// </summary>
    public OAuthProviderOptions Google { get; set; } = new OAuthProviderOptions
    {
        AuthorizeEndpoint = "https://accounts.google.com/o/oauth2/v2/auth",
        TokenEndpoint = "https://oauth2.googleapis.com/token",
        UserInfoEndpoint = "https://www.googleapis.com/oauth2/v3/userinfo",
        Scope = "openid email",
    };

    /// <summary>
    /// Gets the lifetime of a pending authorization state.
    /// </summary>
    public TimeSpan StateLifetime => TimeSpan.FromMinutes(StateTtlMinutes);

    /// <summary>
    /// Gets the lifetime of a one-time login ticket.
    /// </summary>
    public TimeSpan TicketLifetime => TimeSpan.FromSeconds(TicketTtlSeconds);

    /// <summary>
    /// Returns the provider settings for the given kind.
    /// </summary>
    /// <param name="kind">Provider kind.</param>
    /// <returns>Provider settings.</returns>
    public OAuthProviderOptions GetProvider(OAuthProviderKind kind)
    {
        return kind == OAuthProviderKind.Yandex ? Yandex : Google;
    }
}

/// <summary>
/// Per-provider OAuth endpoints, scope and server-controlled redirect URIs.
/// </summary>
public sealed class OAuthProviderOptions
{
    /// <summary>
    /// Gets or sets the provider authorization endpoint.
    /// </summary>
    public string AuthorizeEndpoint { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the provider token endpoint.
    /// </summary>
    public string TokenEndpoint { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the provider user-info endpoint.
    /// </summary>
    public string UserInfoEndpoint { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the requested OAuth scope.
    /// </summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the redirect URI registered with the provider; it points at the backend callback.
    /// </summary>
    public string RedirectUri { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the frontend route the backend redirects to after the callback.
    /// </summary>
    public string FrontendCallbackUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets a value indicating whether the provider has the minimum settings required to start a login.
    /// </summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(AuthorizeEndpoint)
        && !string.IsNullOrWhiteSpace(TokenEndpoint)
        && !string.IsNullOrWhiteSpace(UserInfoEndpoint)
        && !string.IsNullOrWhiteSpace(RedirectUri)
        && !string.IsNullOrWhiteSpace(FrontendCallbackUrl);
}
