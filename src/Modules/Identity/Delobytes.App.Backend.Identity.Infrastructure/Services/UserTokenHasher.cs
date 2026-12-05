using System.Security.Cryptography;
using System.Text;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Microsoft.IdentityModel.Tokens;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Default single-use token generator and hasher.
/// </summary>
public sealed class UserTokenHasher : IUserTokenHasher
{
    private const int TokenBytes = 32;

    /// <inheritdoc/>
    public string Generate()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(TokenBytes);
        return Base64UrlEncoder.Encode(bytes);
    }

    /// <inheritdoc/>
    public string Hash(string token)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
