using System.Security.Cryptography;
using System.Text;

namespace Delobytes.App.Backend.Identity.Application.Services;

/// <summary>
/// Builds the deduplication key of a transactional email. The key includes the token identifier,
/// so every newly issued link produces a new message while a retried enqueue of the same token
/// stays idempotent on the outbox unique index.
/// </summary>
public static class EmailDedupeKey
{
    /// <summary>
    /// Builds a stable key for one token.
    /// </summary>
    /// <param name="scope">Purpose scope, for example <c>email_confirmation</c>.</param>
    /// <param name="tokenId">The token identifier.</param>
    /// <returns>Lower-case hex SHA-256, 64 characters.</returns>
    public static string ForToken(string scope, Guid tokenId)
    {
        byte[] bytes = Encoding.UTF8.GetBytes($"{scope}:{tokenId}");
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}
