using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Modules;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Infrastructure.BackgroundServices;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.App.Backend.Identity.Infrastructure.Services;
using Delobytes.App.Backend.Persistence;
using Delobytes.AspNetCore.Logging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Delobytes.App.Backend.Identity.Infrastructure;

/// <summary>
/// Registers Identity module infrastructure services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds Identity infrastructure services to the DI container.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Configuration.</param>
    /// <param name="connectionString">Connection string.</param>
    /// <param name="jwtSecretKey">Секретный ключ для шифрования токенов.</param>
    /// <param name="yandexClientId">Идентификатор клиента Яндекс ID.</param>
    /// <param name="yandexClientSecret">Секрет клиента Яндекс ID.</param>
    /// <param name="googleClientId">Идентификатор клиента Google ID.</param>
    /// <param name="googleClientSecret">Секрет клиента Google ID.</param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddIdentityInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string? connectionString,
        string? jwtSecretKey,
        string? yandexClientId,
        string? yandexClientSecret,
        string? googleClientId,
        string? googleClientSecret)
    {
        if (connectionString == null)
        {
            throw new InvalidOperationException("Connection string is not configured.");
        }

        if (jwtSecretKey == null)
        {
            throw new InvalidOperationException("Jwt secret key is not configured.");
        }

        // Register JWT token service
        services.AddScoped<IJwtTokenService, JwtTokenService>();

        // Register password hasher
        services.AddScoped<IPasswordHasher, BcryptPasswordHasher>();

        // Register repositories
        services.AddScoped<IUserRepository, Persistence.Repositories.UserRepository>();
        services.AddScoped<ITenantRepository, Persistence.Repositories.TenantRepository>();
        services.AddScoped<ITenantMembershipRepository, Persistence.Repositories.TenantMembershipRepository>();
        services.AddScoped<IInvitationRepository, Persistence.Repositories.InvitationRepository>();
        services.AddScoped<ITenantTaxProfileRepository, Persistence.Repositories.TenantTaxProfileRepository>();
        services.AddScoped<IUserTokenRepository, Persistence.Repositories.UserTokenRepository>();
        services.AddScoped<IUserLegalAcceptanceRepository, Persistence.Repositories.UserLegalAcceptanceRepository>();
        services.AddScoped<IOAuthLoginRepository, Persistence.Repositories.OAuthLoginRepository>();
        services.AddScoped<ISessionRepository, Persistence.Repositories.SessionRepository>();
        services.AddScoped<IIdentityTransactionFactory, Persistence.IdentityTransactionFactory>();
        services.AddScoped<ISessionMetadataProvider, Services.HttpSessionMetadataProvider>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<IUserTokenHasher, Services.UserTokenHasher>();
        services.AddScoped<ITenantSettingsProvider, Services.TenantSettingsProvider>();
        services.AddScoped<ITenantDirectory, Services.TenantDirectory>();
        services.AddScoped<ITenantLegacySettingsReader, Services.TenantLegacySettingsReader>();
        services.AddScoped<ITenantUsageProvider, Services.TenantUsersUsageProvider>();
        services.AddScoped<ITenantTimeService, Services.TenantTimeService>();
        services.AddScoped<ITenantAlertRecipientProvider, Services.TenantAlertRecipientProvider>();
        services.AddScoped<ITenantBillingProfileProvider, Services.TenantBillingProfileProvider>();
        services.AddScoped<IIssuerRequisitesProvider, Services.IssuerRequisitesProvider>();

        services.AddModuleDbContext<IdentityDbContext>((_, options) =>
            options.UseNpgsql(connectionString, npgsqlOptions =>
                npgsqlOptions.MigrationsHistoryTable("__IdentityMigrationsHistory", "identity")));

        services.AddOptions<IdentityOptions>()
            .Bind(configuration.GetSection("Identity"));

        services.AddOptions<OAuthOptions>()
            .Bind(configuration.GetSection("OAuth"));

        services.Configure<OAuthLoginCleanupOptions>(configuration.GetSection("OAuthLoginCleanup"));

        services.AddOptions<SessionOptions>()
            .Bind(configuration.GetSection("Sessions"));

        services.AddSingleton<IUserAuthorizationCache, UserAuthorizationCache>();

        // Every authentication entry point issues its session through this service.
        services.AddScoped<IUserSessionIssuer, UserSessionIssuer>();

        // OAuth providers are resolved by kind through IEnumerable<IOAuthProvider>.
        services.AddHttpClient("YandexOAuth");
        services.AddScoped<IOAuthProvider>(sp =>
        {
            IHttpClientFactory factory = sp.GetRequiredService<IHttpClientFactory>();
            HttpClient httpClient = factory.CreateClient("YandexOAuth");
            OAuthOptions oauthOptions = sp.GetRequiredService<IOptions<OAuthOptions>>().Value;
            return new YandexOAuthProvider(
                httpClient,
                yandexClientId ?? string.Empty,
                yandexClientSecret ?? string.Empty,
                oauthOptions.Yandex);
        });

        services.AddHttpClient("GoogleOAuth");
        services.AddScoped<IOAuthProvider>(sp =>
        {
            IHttpClientFactory factory = sp.GetRequiredService<IHttpClientFactory>();
            HttpClient httpClient = factory.CreateClient("GoogleOAuth");
            OAuthOptions oauthOptions = sp.GetRequiredService<IOptions<OAuthOptions>>().Value;
            return new GoogleOAuthProvider(
                httpClient,
                googleClientId ?? string.Empty,
                googleClientSecret ?? string.Empty,
                oauthOptions.Google);
        });

        // Configure JWT Authentication
        IConfigurationSection jwtSettings = configuration.GetSection("JwtSettings");
        string issuer = jwtSettings["Issuer"] ?? "Delobytes.App.Backend";
        string audience = jwtSettings["Audience"] ?? "Delobytes.App.Frontend";

        // Avoid claim mapping to old ms soap namespaces.
        // Avoid replace "role" by "http://schemas.microsoft.com/ws/2008/06/identity/claims/role"
        // This is required to be instantiated before the OpenIdConnectOptions starts getting configured.
        JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();
        JwtSecurityTokenHandler.DefaultMapInboundClaims = false;

        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,
                ValidIssuer = issuer,
                ValidAudience = audience,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecretKey)),
                NameClaimType = JwtClaimNames.Subject,
                RoleClaimType = JwtClaimNames.Role,
                ClockSkew = TimeSpan.FromSeconds(5)
            };

            // A password change records TokensValidAfter; tokens issued earlier are rejected.
            // The value is cached for a minute, so most requests do not query the database.
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    ClaimsPrincipal? principal = context.Principal;
                    string? subject = principal?.FindFirst(JwtClaimNames.Subject)?.Value;
                    string? issuedAt = principal?.FindFirst(JwtClaimNames.IssuedAt)?.Value;
                    string? tenantClaim = principal?.FindFirst(JwtClaimNames.TenantId)?.Value;

                    if (!Guid.TryParse(subject, out Guid userId)
                        || !long.TryParse(issuedAt, NumberStyles.Integer, CultureInfo.InvariantCulture, out long issuedAtSeconds))
                    {
                        context.Fail("Token is missing required claims.");
                        return;
                    }

                    Guid? tenantId = null;

                    if (!string.IsNullOrEmpty(tenantClaim))
                    {
                        if (!Guid.TryParse(tenantClaim, out Guid parsedTenantId))
                        {
                            context.Fail("Token has an invalid tenant identifier.");
                            return;
                        }

                        tenantId = parsedTenantId;
                    }

                    string? sessionClaim = principal?.FindFirst(JwtClaimNames.SessionId)?.Value;

                    if (!Guid.TryParse(sessionClaim, out Guid sessionId))
                    {
                        context.Fail("Token is missing a valid session identifier.");
                        return;
                    }

                    ISessionService sessions = context.HttpContext.RequestServices
                        .GetRequiredService<ISessionService>();

                    SessionValidationSnapshot? sessionSnapshot = await sessions.GetActiveSnapshotAsync(
                        sessionId,
                        userId,
                        context.HttpContext.RequestAborted);

                    if (sessionSnapshot is null)
                    {
                        context.Fail("Session is revoked or expired.");
                        return;
                    }

                    // The session owns the active tenant; a token minted before a tenant switch
                    // carries the previous tenant claim and must be rejected.
                    if (sessionSnapshot.TenantId != tenantId)
                    {
                        context.Fail("Token tenant does not match the active session tenant.");
                        return;
                    }

                    IUserAuthorizationCache cache = context.HttpContext.RequestServices
                        .GetRequiredService<IUserAuthorizationCache>();

                    if (!cache.TryGet(userId, tenantId, out UserAuthorizationSnapshot? snapshot))
                    {
                        IUserRepository users = context.HttpContext.RequestServices
                            .GetRequiredService<IUserRepository>();

                        snapshot = await users.FindAuthorizationSnapshotAsync(
                            userId,
                            tenantId,
                            context.HttpContext.RequestAborted);

                        cache.Set(userId, tenantId, snapshot);
                    }

                    if (snapshot is null || !snapshot.UserIsActive)
                    {
                        context.Fail("User account is inactive or does not exist.");
                        return;
                    }

                    // iat has one-second precision. Comparing whole seconds accepts tokens
                    // issued in the same second as the password change, so a fresh login is
                    // never rejected; earlier tokens are still revoked. Grace is under one second.
                    if (snapshot.TokensValidAfter.HasValue
                        && issuedAtSeconds < snapshot.TokensValidAfter.Value.ToUnixTimeSeconds())
                    {
                        context.Fail("Token was revoked by a password change.");
                        return;
                    }

                    if (!tenantId.HasValue)
                    {
                        return;
                    }

                    if (!snapshot.MembershipIsActive || !snapshot.Role.HasValue || !snapshot.TenantIsActive)
                    {
                        context.Fail("Tenant membership is not active.");
                        return;
                    }

                    ClaimsIdentity? identity = principal?.Identity as ClaimsIdentity;

                    if (identity is null)
                    {
                        context.Fail("Token principal has no identity.");
                        return;
                    }

                    foreach (Claim roleClaim in identity.FindAll(JwtClaimNames.Role).ToArray())
                    {
                        identity.RemoveClaim(roleClaim);
                    }

                    identity.AddClaim(new Claim(JwtClaimNames.Role, snapshot.Role.Value.ToString()));
                },
            };
        });

        services.AddClaimsLogging(options =>
        {
            options.UserIdClaimName = JwtClaimNames.Subject;
            options.TenantIdClaimName = JwtClaimNames.TenantId;
        });

        // Authorization for module commands and queries is enforced by the MediatR
        // AuthorizationBehaviour pipeline in the host (Contracts.Authorization.IRequireRole).
        // The plain [Authorize] attribute on controllers relies on the default policy
        // registered by the framework, so no named policies are defined here.
        services.AddAuthorization();

        // All module background jobs honour the host-wide Background:Enabled switch.
        services.AddModuleHostedService<OAuthLoginCleanupHostedService>(configuration);
        services.AddModuleHostedService<SessionCleanupHostedService>(configuration);

        return services;
    }
}
