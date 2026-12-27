using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Implementation of JWT token service.
/// </summary>
public class JwtTokenService : IJwtTokenService
{
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _timeProvider;

    /// <param name="configuration">Application configuration.</param>
    /// <param name="timeProvider">Clock used for the token's issue and expiry instants.</param>
    public JwtTokenService(IConfiguration configuration, TimeProvider timeProvider)
    {
        _configuration = configuration;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public string GenerateToken(Guid userId, Guid? tenantId, Role? role)
    {
        return GenerateToken(userId, tenantId, role, null);
    }

    /// <inheritdoc/>
    public string GenerateToken(Guid userId, Guid? tenantId, Role? role, Guid? sessionId)
    {
        IConfigurationSection secrets = _configuration.GetSection("AppSecrets");
        string secretKey = secrets["JwtSecretKey"] ?? throw new InvalidOperationException("JwtSettings:SecretKey is not configured.");
        IConfigurationSection jwtSettings = _configuration.GetSection("JwtSettings");
        string issuer = jwtSettings["Issuer"] ?? "Delobytes.App.Backend";
        string audience = jwtSettings["Audience"] ?? "Delobytes.App.Frontend";
        int expirationMinutes = int.Parse(jwtSettings["ExpirationMinutes"] ?? "15", CultureInfo.InvariantCulture);

        SymmetricSecurityKey securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey));
        SigningCredentials credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);

        List<Claim> claims = new List<Claim>
        {
            new Claim(JwtClaimNames.Subject, userId.ToString()),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim(JwtClaimNames.IssuedAt, _timeProvider.GetUtcNow().ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
        };

        // Add tenant and role claims only if user has a tenant
        if (tenantId.HasValue)
        {
            claims.Add(new Claim(JwtClaimNames.TenantId, tenantId.Value.ToString()));
        }

        if (role.HasValue)
        {
            claims.Add(new Claim(JwtClaimNames.Role, role.Value.ToString()));
        }

        if (sessionId.HasValue)
        {
            claims.Add(new Claim(JwtClaimNames.SessionId, sessionId.Value.ToString()));
        }

        JwtSecurityToken token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            expires: _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(expirationMinutes),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
