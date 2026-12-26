using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;
using Delobytes.Testing;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

/// <summary>
/// Tests the relational branch of <see cref="OAuthLoginRepository"/> on SQLite: the state is
/// consumed only when state hash, browser binding and provider all match, so a wrong callback
/// leaves the pending login usable.
/// </summary>
public class OAuthLoginRepositoryTests : IDisposable
{
    private const string RawState = "raw-state";
    private const string BindingToken = "raw-binding";
    private const string Provider = "Google";
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;

    public OAuthLoginRepositoryTests()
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

    [Fact]
    public async Task ConsumeState_ValidBindingAndProvider_ConsumesOnce()
    {
        // Arrange
        await SeedStateAsync(Now.AddMinutes(5));

        // Act
        OAuthAuthorizationState? first = await ConsumeAsync(
            OAuthPkce.Hash(RawState),
            OAuthPkce.Hash(BindingToken),
            Provider);
        OAuthAuthorizationState? second = await ConsumeAsync(
            OAuthPkce.Hash(RawState),
            OAuthPkce.Hash(BindingToken),
            Provider);

        // Assert
        first.Should().NotBeNull();
        first!.ConsumedAt.Should().Be(Now);
        second.Should().BeNull();
    }

    [Fact]
    public async Task ConsumeState_WrongBinding_DoesNotConsumeState()
    {
        // Arrange
        await SeedStateAsync(Now.AddMinutes(5));

        // Act
        OAuthAuthorizationState? wrong = await ConsumeAsync(
            OAuthPkce.Hash(RawState),
            OAuthPkce.Hash("another-binding"),
            Provider);

        // Assert
        wrong.Should().BeNull();
        (await ReadConsumedAtAsync()).Should().BeNull();

        OAuthAuthorizationState? valid = await ConsumeAsync(
            OAuthPkce.Hash(RawState),
            OAuthPkce.Hash(BindingToken),
            Provider);
        valid.Should().NotBeNull();
    }

    [Fact]
    public async Task ConsumeState_WrongProvider_DoesNotConsumeState()
    {
        // Arrange
        await SeedStateAsync(Now.AddMinutes(5));

        // Act
        OAuthAuthorizationState? wrong = await ConsumeAsync(
            OAuthPkce.Hash(RawState),
            OAuthPkce.Hash(BindingToken),
            "Yandex");

        // Assert
        wrong.Should().BeNull();
        (await ReadConsumedAtAsync()).Should().BeNull();

        OAuthAuthorizationState? valid = await ConsumeAsync(
            OAuthPkce.Hash(RawState),
            OAuthPkce.Hash(BindingToken),
            Provider);
        valid.Should().NotBeNull();
    }

    [Fact]
    public async Task ConsumeState_Expired_ReturnsNullWithoutConsuming()
    {
        // Arrange
        await SeedStateAsync(Now.AddMinutes(-1));

        // Act
        OAuthAuthorizationState? state = await ConsumeAsync(
            OAuthPkce.Hash(RawState),
            OAuthPkce.Hash(BindingToken),
            Provider);

        // Assert
        state.Should().BeNull();
        (await ReadConsumedAtAsync()).Should().BeNull();
    }

    private async Task<OAuthAuthorizationState?> ConsumeAsync(
        string stateHash,
        string bindingHash,
        string provider)
    {
        using IServiceScope scope = _provider.CreateScope();
        IOAuthLoginRepository repository = scope.ServiceProvider.GetRequiredService<IOAuthLoginRepository>();

        return await repository.ConsumeStateAsync(stateHash, bindingHash, provider, Now, CancellationToken.None);
    }

    private async Task SeedStateAsync(DateTimeOffset expiresAt)
    {
        using IServiceScope scope = _provider.CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        context.OAuthAuthorizationStates.Add(new OAuthAuthorizationState
        {
            Id = EntityId.New(),
            StateHash = OAuthPkce.Hash(RawState),
            Provider = Provider,
            RedirectUri = "https://api.example.test/api/auth/google/callback",
            CodeVerifier = "verifier",
            BindingHash = OAuthPkce.Hash(BindingToken),
            CreatedAt = Now.AddMinutes(-1),
            ExpiresAt = expiresAt,
        });

        await context.SaveChangesAsync();
    }

    private async Task<DateTimeOffset?> ReadConsumedAtAsync()
    {
        using IServiceScope scope = _provider.CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        OAuthAuthorizationState? state = await context.OAuthAuthorizationStates
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.StateHash == OAuthPkce.Hash(RawState));

        return state?.ConsumedAt;
    }
}
