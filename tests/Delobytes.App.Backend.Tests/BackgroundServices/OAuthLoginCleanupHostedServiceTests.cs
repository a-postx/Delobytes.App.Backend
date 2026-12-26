using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.BackgroundServices;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Delobytes.App.Backend.Tests.BackgroundServices;

/// <summary>
/// Tests <see cref="OAuthLoginCleanupHostedService"/>: states and tickets whose expiry passed more
/// than the retention period ago are deleted, while rows within retention and live rows are kept.
/// </summary>
[Collection("BackgroundServices")]
public class OAuthLoginCleanupHostedServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;

    public OAuthLoginCleanupHostedServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        ServiceCollection services = new ServiceCollection();
        services.AddSingleton<ITenantContext>(new StubTenantContext { TenantId = null });
        services.AddSingleton<DbContextOptions<IdentityDbContext>>(
            new DbContextOptionsBuilder<IdentityDbContext>()
                .UseSqlite(_connection)
                .Options);
        services.AddScoped<IdentityDbContext>(provider => new SqliteIdentityDbContext(
            provider.GetRequiredService<DbContextOptions<IdentityDbContext>>(),
            provider.GetRequiredService<ITenantContext>()));
        services.AddScoped<IOAuthLoginRepository, OAuthLoginRepository>();

        _provider = services.BuildServiceProvider();

        using IServiceScope scope = _provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    private OAuthLoginCleanupHostedService BuildService(int retentionDays = 14)
    {
        return new OAuthLoginCleanupHostedService(
            _provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new OAuthLoginCleanupOptions
            {
                RetentionDays = retentionDays,
                IntervalHours = 24,
            }),
            NullLogger<OAuthLoginCleanupHostedService>.Instance,
            new FixedTimeProvider(Now));
    }

    [Fact]
    public async Task Cleanup_ExpiredStatesAndTicketsPastRetention_AreDeleted()
    {
        // Arrange
        Guid userId = await SeedUserAsync();
        await SeedStateAsync("expired-old-state", Now.AddDays(-20));
        await SeedTicketAsync(userId, "expired-old-ticket", Now.AddDays(-20));

        // Act
        int deleted = await BuildService().CleanupAsync(Now, CancellationToken.None);

        // Assert
        deleted.Should().Be(2);
        await AssertCountsAsync(expectedStates: 0, expectedTickets: 0);
    }

    [Fact]
    public async Task Cleanup_EntriesWithinRetentionAndLiveEntries_AreKept()
    {
        // Arrange
        Guid userId = await SeedUserAsync();
        await SeedStateAsync("expired-recent-state", Now.AddDays(-13));
        await SeedStateAsync("active-state", Now.AddMinutes(5));
        await SeedTicketAsync(userId, "expired-recent-ticket", Now.AddDays(-13));
        await SeedTicketAsync(userId, "active-ticket", Now.AddMinutes(1));

        // Act
        int deleted = await BuildService().CleanupAsync(Now, CancellationToken.None);

        // Assert
        deleted.Should().Be(0);
        await AssertCountsAsync(expectedStates: 2, expectedTickets: 2);
    }

    [Fact]
    public async Task Cleanup_InvalidRetention_FallsBackToFourteenDays()
    {
        // Arrange
        await SeedStateAsync("past-fallback-window", Now.AddDays(-15));
        await SeedStateAsync("within-fallback-window", Now.AddDays(-13));

        // Act
        int deleted = await BuildService(retentionDays: 0).CleanupAsync(Now, CancellationToken.None);

        // Assert
        deleted.Should().Be(1);
        await AssertCountsAsync(expectedStates: 1, expectedTickets: 0);
    }

    [Fact]
    public async Task Cleanup_SecondRun_DeletesNothing()
    {
        // Arrange
        Guid userId = await SeedUserAsync();
        await SeedStateAsync("expired-old-state", Now.AddDays(-20));
        await SeedTicketAsync(userId, "expired-old-ticket", Now.AddDays(-20));

        OAuthLoginCleanupHostedService service = BuildService();
        await service.CleanupAsync(Now, CancellationToken.None);

        // Act
        int deleted = await service.CleanupAsync(Now, CancellationToken.None);

        // Assert
        deleted.Should().Be(0);
    }

    private async Task<Guid> SeedUserAsync()
    {
        using IServiceScope scope = _provider.CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        User user = new User
        {
            Id = EntityId.New(),
            ExternalId = "google-sub-001",
            IdentityProvider = "GoogleID",
            Email = "ivan@gmail.com",
            NormalizedEmail = "ivan@gmail.com",
            CreatedAt = Now,
            IsActive = true,
        };

        context.Users.Add(user);
        await context.SaveChangesAsync();

        return user.Id;
    }

    private async Task SeedStateAsync(string rawState, DateTimeOffset expiresAt)
    {
        using IServiceScope scope = _provider.CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        context.OAuthAuthorizationStates.Add(new OAuthAuthorizationState
        {
            Id = EntityId.New(),
            StateHash = OAuthPkce.Hash(rawState),
            Provider = "Google",
            RedirectUri = "https://api.example.test/api/auth/google/callback",
            CodeVerifier = "verifier",
            BindingHash = OAuthPkce.Hash("binding"),
            CreatedAt = Now.AddDays(-20),
            ExpiresAt = expiresAt,
        });

        await context.SaveChangesAsync();
    }

    private async Task SeedTicketAsync(Guid userId, string rawTicket, DateTimeOffset expiresAt)
    {
        using IServiceScope scope = _provider.CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        context.OAuthLoginTickets.Add(new OAuthLoginTicket
        {
            Id = EntityId.New(),
            UserId = userId,
            TicketHash = OAuthPkce.Hash(rawTicket),
            BindingHash = OAuthPkce.Hash("binding"),
            CreatedAt = Now.AddDays(-20),
            ExpiresAt = expiresAt,
        });

        await context.SaveChangesAsync();
    }

    private async Task AssertCountsAsync(int expectedStates, int expectedTickets)
    {
        using IServiceScope scope = _provider.CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        (await context.OAuthAuthorizationStates.CountAsync()).Should().Be(expectedStates);
        (await context.OAuthLoginTickets.CountAsync()).Should().Be(expectedTickets);
    }

    // SQLite cannot compare DateTimeOffset in SQL; storing it as UTC ticks lets the cleanup
    // predicate execute server-side, the way Npgsql does with timestamptz.
    private sealed class SqliteIdentityDbContext : IdentityDbContext
    {
        public SqliteIdentityDbContext(DbContextOptions<IdentityDbContext> options, ITenantContext tenantContext)
            : base(options, tenantContext)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (IMutableProperty property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(DateTimeOffset))
                    {
                        property.SetValueConverter(new ValueConverter<DateTimeOffset, long>(
                            value => value.ToUnixTimeMilliseconds(),
                            value => DateTimeOffset.FromUnixTimeMilliseconds(value)));
                    }
                    else if (property.ClrType == typeof(DateTimeOffset?))
                    {
                        property.SetValueConverter(new ValueConverter<DateTimeOffset?, long?>(
                            value => value.HasValue ? value.Value.ToUnixTimeMilliseconds() : null,
                            value => value.HasValue ? DateTimeOffset.FromUnixTimeMilliseconds(value.Value) : null));
                    }
                }
            }
        }
    }
}
