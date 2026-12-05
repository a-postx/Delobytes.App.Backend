namespace Delobytes.App.Backend.Identity.Application.Interfaces;

/// <summary>
/// Generates single-use tokens and hashes them for storage. Raw tokens leave the process only
/// inside the email link; the database holds nothing but the hash.
/// </summary>
public interface IUserTokenHasher
{
    /// <summary>
    /// Creates a new cryptographically random token.
    /// </summary>
    /// <returns>A URL-safe token suitable for a query string.</returns>
    public string Generate();

    /// <summary>
    /// Computes the stored form of a token.
    /// </summary>
    /// <param name="token">The token presented by the user.</param>
    /// <returns>Lower-case hex SHA-256 of the token.</returns>
    public string Hash(string token);
}
