using Delobytes.App.Backend.Billing.Infrastructure.Persistence;
using Delobytes.App.Backend.Billing.Infrastructure.Services;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence;
using Delobytes.App.Backend.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Tests.Api;

/// <summary>
/// Boots the real pipeline for authentication HTTP tests: Identity persistence is replaced with
/// an in-memory database and both OAuth providers with deterministic stubs, so no external
/// service is contacted. Rate limits are raised by default; <see cref="RateLimitAuthApiHost"/>
/// keeps the production defaults.
/// </summary>
public class AuthApiHost : IAsyncLifetime
{
    private static readonly Dictionary<string, string?> BaseSettings = new()
    {
        ["YC:Enabled"] = "false",
        ["Database:MigrateOnStartup"] = "false",
        ["Background:Enabled"] = "false",
        ["Messaging:UseInMemory"] = "true",
        ["Observability:UseRemoteSink"] = "false",
        ["Notifications:Enabled"] = "false",

        // Only satisfies startup validation; the in-memory identity context replaces the real one.
        ["AppSecrets:ConnectionString"] = "Host=localhost;Database=delobytes_tests;Username=tests;Password=tests",
        ["AppSecrets:JwtSecretKey"] = "tests-only-signing-key-0123456789abcdef",
        ["AppSecrets:YandexClientId"] = "stub-yandex-client",
        ["AppSecrets:YandexClientSecret"] = "stub-yandex-secret",
        ["AppSecrets:GoogleClientId"] = "stub-google-client",
        ["AppSecrets:GoogleClientSecret"] = "stub-google-secret",

        // OAuth flow settings: test server is plain HTTP, so the binding cookie is not Secure.
        ["OAuth:SecureCookies"] = "false",
        ["Sessions:SecureCookies"] = "false",
        ["OAuth:Yandex:RedirectUri"] = "https://api.example.test/api/auth/yandex/callback",
        ["OAuth:Yandex:FrontendCallbackUrl"] = "https://app.example.test/auth/yandex/callback",
        ["OAuth:Google:RedirectUri"] = "https://api.example.test/api/auth/google/callback",
        ["OAuth:Google:FrontendCallbackUrl"] = "https://app.example.test/auth/google/callback",
    };

    private WebApplication _app = null!;

    public HttpClient Client { get; private set; } = null!;

    public IServiceProvider Services => _app.Services;

    protected virtual IReadOnlyDictionary<string, string?> ExtraSettings { get; } = new Dictionary<string, string?>
    {
        // Functional tests must not exhaust the production buckets.
        ["RateLimiting:LoginPerMinute"] = "1000",
        ["RateLimiting:RegisterPerMinute"] = "1000",
        ["RateLimiting:OAuthCallbackPerMinute"] = "1000",
        ["RateLimiting:OAuthAuthorizePerMinute"] = "1000",
        ["RateLimiting:OAuthExchangePerMinute"] = "1000",
        ["RateLimiting:RefreshPerMinute"] = "1000",
        ["RateLimiting:LogoutPerMinute"] = "1000",
        ["RateLimiting:ChangePasswordPerMinute"] = "1000",
    };

    public async ValueTask InitializeAsync()
    {
        string databaseName = "auth-http-" + Guid.NewGuid().ToString("N");

        Dictionary<string, string?> settings = new(BaseSettings, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string?> setting in ExtraSettings)
        {
            settings[setting.Key] = setting.Value;
        }

        _app = await Program.CreateApp(
            Array.Empty<string>(),
            builder =>
            {
                builder.WebHost.UseTestServer();
                builder.Configuration.AddInMemoryCollection(settings);
            },
            services => ConfigureTestServices(services, databaseName));

        await _app.StartAsync();

        using (IServiceScope scope = _app.Services.CreateScope())
        {
            PlanCatalogSeeder seeder = scope.ServiceProvider.GetRequiredService<PlanCatalogSeeder>();
            await seeder.SeedPlansAsync();
        }

        Client = _app.GetTestServer().CreateClient();
    }

    /// <summary>
    /// Creates a client whose requests start with the given connection context, so tests can
    /// simulate a reverse proxy address and forwarded headers.
    /// </summary>
    public HttpClient CreateClient(Action<HttpContext> configureContext)
    {
        TestServer server = _app.GetTestServer();
        return new HttpClient(server.CreateHandler(configureContext), disposeHandler: true)
        {
            BaseAddress = server.BaseAddress,
        };
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();

        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    private static void ConfigureTestServices(IServiceCollection services, string databaseName)
    {
        // The module registration left both the context and the Npgsql options configuration
        // behind; the options configuration is what actually applies UseNpgsql, so it must go too.
        services.RemoveAll<IdentityDbContext>();
        services.RemoveAll<DbContextOptions<IdentityDbContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<IdentityDbContext>>();
        services.AddModuleDbContext<IdentityDbContext>(
            (_, options) => options.UseInMemoryDatabase(databaseName));

        // Registration enqueues a confirmation email; the outbox must not reach the real Npgsql
        // instance the production registration points at.
        services.RemoveAll<NotificationsDbContext>();
        services.RemoveAll<DbContextOptions<NotificationsDbContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<NotificationsDbContext>>();
        services.AddModuleDbContext<NotificationsDbContext>(
            (_, options) => options.UseInMemoryDatabase(databaseName + "-notifications"));

        services.RemoveAll<BillingDbContext>();
        services.RemoveAll<DbContextOptions<BillingDbContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<BillingDbContext>>();
        services.AddModuleDbContext<BillingDbContext>(
            (_, options) => options.UseInMemoryDatabase(databaseName + "-billing"));

        services.RemoveAll<IOAuthProvider>();
        services.AddScoped<IOAuthProvider>(sp =>
        {
            OAuthOptions options = sp.GetRequiredService<IOptions<OAuthOptions>>().Value;
            return new StubOAuthProvider(
                OAuthProviderKind.Yandex,
                "YandexID",
                new OAuthUserInfo { ExternalId = "stub-yandex-sub", Email = "stub-yandex@example.com", EmailVerified = true },
                "https://stub-yandex.example",
                options.Yandex);
        });
        services.AddScoped<IOAuthProvider>(sp =>
        {
            OAuthOptions options = sp.GetRequiredService<IOptions<OAuthOptions>>().Value;
            return new StubOAuthProvider(
                OAuthProviderKind.Google,
                "GoogleID",
                new OAuthUserInfo { ExternalId = "stub-google-sub", Email = "stub-google@example.com", EmailVerified = true },
                "https://stub-google.example",
                options.Google);
        });
    }

    private sealed class StubOAuthProvider : IOAuthProvider
    {
        private readonly OAuthUserInfo _userInfo;
        private readonly string _authorizeOrigin;
        private readonly OAuthProviderOptions _options;

        public StubOAuthProvider(
            OAuthProviderKind kind,
            string identityProviderName,
            OAuthUserInfo userInfo,
            string authorizeOrigin,
            OAuthProviderOptions options)
        {
            Kind = kind;
            IdentityProviderName = identityProviderName;
            _userInfo = userInfo;
            _authorizeOrigin = authorizeOrigin;
            _options = options;
        }

        public OAuthProviderKind Kind { get; }

        public string IdentityProviderName { get; }

        public bool IsConfigured => _options.IsConfigured;

        public string RedirectUri => _options.RedirectUri;

        public string FrontendCallbackUrl => _options.FrontendCallbackUrl;

        public string BuildAuthorizationUrl(string state, string codeChallenge)
        {
            List<string> parameters = new List<string>
            {
                "response_type=code",
                $"client_id=stub-{Kind}",
                $"redirect_uri={Uri.EscapeDataString(RedirectUri)}",
                $"state={Uri.EscapeDataString(state)}",
                $"code_challenge={Uri.EscapeDataString(codeChallenge)}",
                "code_challenge_method=S256",
            };

            return $"{_authorizeOrigin}/authorize?{string.Join("&", parameters)}";
        }

        public Task<OAuthUserInfo> AuthorizeAsync(
            string code,
            string redirectUri,
            string codeVerifier,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(_userInfo);
        }
    }
}

/// <summary>
/// Same host with production rate-limit defaults, used to verify the 429 responses.
/// </summary>
public sealed class RateLimitAuthApiHost : AuthApiHost
{
    protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; }
        = new Dictionary<string, string?>();
}
