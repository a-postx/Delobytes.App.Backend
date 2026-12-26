using Delobytes.App.Backend.Identity.Application.Models;

namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Abstraction over one external identity provider's OAuth 2.0 authorization-code flow.
/// Implementations own everything provider-specific: endpoints, token transport,
/// payload shape and the local identity-provider name stored on the user.
/// </summary>
public interface IOAuthProvider
{
    /// <summary>
    /// Gets the provider kind used to select the implementation.
    /// </summary>
    public OAuthProviderKind Kind { get; }

    /// <summary>
    /// Gets the value stored in <c>User.IdentityProvider</c> for accounts created by this provider.
    /// </summary>
    public string IdentityProviderName { get; }

    /// <summary>
    /// Gets a value indicating whether the provider has client credentials and a server-configured
    /// redirect URI, so a login can be started.
    /// </summary>
    public bool IsConfigured { get; }

    /// <summary>
    /// Gets the server-configured redirect URI registered with the provider.
    /// </summary>
    public string RedirectUri { get; }

    /// <summary>
    /// Gets the frontend route the backend redirects to after a completed callback.
    /// </summary>
    public string FrontendCallbackUrl { get; }

    /// <summary>
    /// Builds the provider authorization URL with PKCE S256 parameters. The redirect URI comes
    /// from server configuration and is never taken from the request.
    /// </summary>
    /// <param name="state">Opaque server-issued state value.</param>
    /// <param name="codeChallenge">PKCE S256 code challenge derived from the server-held verifier.</param>
    /// <returns>Absolute authorization URL.</returns>
    public string BuildAuthorizationUrl(string state, string codeChallenge);

    /// <summary>
    /// Exchanges an authorization code for a provider token and fetches the user profile.
    /// </summary>
    /// <param name="code">Authorization code received from the provider.</param>
    /// <param name="redirectUri">Server-stored redirect URI used in the original authorization request.</param>
    /// <param name="codeVerifier">PKCE code verifier stored with the authorization state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Normalized user profile.</returns>
    public Task<OAuthUserInfo> AuthorizeAsync(
        string code,
        string redirectUri,
        string codeVerifier,
        CancellationToken cancellationToken);
}
