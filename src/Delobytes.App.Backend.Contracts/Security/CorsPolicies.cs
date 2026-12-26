namespace Delobytes.App.Backend.Contracts.Security;

/// <summary>
/// CORS policy names shared between the host and module endpoints.
/// </summary>
public static class CorsPolicies
{
    /// <summary>
    /// Policy for OAuth endpoints that require the browser-binding cookie: only the configured
    /// frontend origins are allowed, with credentials.
    /// </summary>
    public const string OAuthFrontend = "oauth-frontend";
}
