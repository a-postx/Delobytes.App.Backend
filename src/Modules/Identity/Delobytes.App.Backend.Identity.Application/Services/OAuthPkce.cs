using System.Security.Cryptography;
using System.Text;

namespace Delobytes.App.Backend.Identity.Application.Services;

/// <summary>
/// OAuth 2.0 PKCE (RFC 7636) helpers and opaque token generation/hashing shared by the OAuth
/// login commands. The code verifier stays on the server and never appears in a URL sent to the
/// frontend.
/// </summary>
public static class OAuthPkce
{
    private const int TokenBytes = 32;

    /// <summary>
    /// Generates a cryptographically random base64url token for state, binding or tickets.
    /// </summary>
    /// <returns>43-character base64url token.</returns>
    public static string CreateToken()
    {
        return Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));
    }

    /// <summary>
    /// Generates a PKCE code verifier (43 base64url characters, RFC 7636 compliant).
    /// </summary>
    /// <returns>Code verifier.</returns>
    public static string CreateCodeVerifier()
    {
        return Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));
    }

    /// <summary>
    /// Derives the S256 code challenge from a code verifier.
    /// </summary>
    /// <param name="codeVerifier">PKCE code verifier.</param>
    /// <returns>base64url-encoded SHA-256 of the verifier.</returns>
    public static string CreateCodeChallenge(string codeVerifier)
    {
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        return Base64UrlEncode(hash);
    }

    /// <summary>
    /// Returns the lower-case hex SHA-256 of a token, matching the storage format of single-use tokens.
    /// </summary>
    /// <param name="token">Raw token.</param>
    /// <returns>64-character lower-case hex hash.</returns>
    public static string Hash(string token)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// Compares two token hashes without leaking their contents through timing.
    /// </summary>
    /// <param name="left">First value.</param>
    /// <param name="right">Second value.</param>
    /// <returns><see langword="true"/> when both values are non-null and equal.</returns>
    public static bool FixedTimeEquals(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return false;
        }

        byte[] leftBytes = Encoding.UTF8.GetBytes(left);
        byte[] rightBytes = Encoding.UTF8.GetBytes(right);

        return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
