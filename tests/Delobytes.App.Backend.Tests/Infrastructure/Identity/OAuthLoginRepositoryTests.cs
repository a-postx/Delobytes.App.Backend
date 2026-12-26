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
/// Tests the relational branch of <see cref="OAuthLoginRepository"/> on SQLite: states and
/// one-time tickets are consumed only when hashes, browser binding and expiry match, so a wrong
/// attempt leaves the pending login usable.
/// </summary>
public class OAuthLoginRepositoryTests : IDisposable
{
    private const string RawState = "raw-state";
    private const string RawTicket = "raw-ticket";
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

    [Fact]
    public async Task ConsumeTicket_ValidBinding_ConsumesOnce()
    {
        // Arrange
        Guid userId = await SeedUserAsync();
        await SeedTicketAsync(userId, Now.AddSeconds(30));

        // Act
        OAuthLoginTicket? first = await ConsumeTicketAsync(
            OAuthPkce.Hash(RawTicket),
            OAuthPkce.Hash(BindingToken));
        OAuthLoginTicket? second = await ConsumeTicketAsync(
            OAuthPkce.Hash(RawTicket),
            OAuthPkce.Hash(BindingToken));

        // Assert
        first.Should().NotBeNull();
        first!.ConsumedAt.Should().Be(Now);
        first.TicketHash.Should().Be(OAuthPkce.Hash(RawTicket));
        second.Should().BeNull();
        (await ReadTicketConsumedAtAsync()).Should().Be(Now);
    }

    [Fact]
    public async Task ConsumeTicket_WrongBinding_DoesNotConsumeTicket()
    {
        // Arrange
        Guid userId = await SeedUserAsync();
        await SeedTicketAsync(userId, Now.AddSeconds(30));

        // Act
        OAuthLoginTicket? wrong = await ConsumeTicketAsync(
            OAuthPkce.Hash(RawTicket),
            OAuthPkce.Hash("another-binding"));

        // Assert
        wrong.Should().BeNull();
        (await ReadTicketConsumedAtAsync()).Should().BeNull();

        OAuthLoginTicket? valid = await ConsumeTicketAsync(
            OAuthPkce.Hash(RawTicket),
            OAuthPkce.Hash(BindingToken));
        valid.Should().NotBeNull();
    }

    [Fact]
    public async Task ConsumeTicket_Expired_ReturnsNullWithoutConsuming()
    {
        // Arrange
        Guid userId = await SeedUserAsync();
        await SeedTicketAsync(userId, Now.AddSeconds(-1));

        // Act
        OAuthLoginTicket? ticket = await ConsumeTicketAsync(
            OAuthPkce.Hash(RawTicket),
            OAuthPkce.Hash(BindingToken));

        // Assert
        ticket.Should().BeNull();
        (await ReadTicketConsumedAtAsync()).Should().BeNull();
    }

    [Fact]
    public async Task ConsumeTicket_AlreadyConsumed_ReturnsNull()
    {
        // Arrange
        Guid userId = await SeedUserAsync();
        DateTimeOffset consumedAt = Now.AddSeconds(-10);
        await SeedTicketAsync(userId, Now.AddSeconds(30), consumedAt);

        // Act
        OAuthLoginTicket? ticket = await ConsumeTicketAsync(
            OAuthPkce.Hash(RawTicket),
            OAuthPkce.Hash(BindingToken));

        // Assert
        ticket.Should().BeNull();
        (await ReadTicketConsumedAtAsync()).Should().Be(consumedAt);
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

    private async Task<Guid> SeedUserAsync()
    {
        using IServiceScope scope = _provider.CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        User user = new User
        {
            Id = EntityId.New(),
            ExternalId = $"google-{Guid.NewGuid():N}",
            IdentityProvider = "GoogleID",
            Email = "ticket-test@example.com",
            NormalizedEmail = "ticket-test@example.com",
            CreatedAt = Now,
            IsActive = true,
        };

        context.Users.Add(user);
        await context.SaveChangesAsync();

        return user.Id;
    }

    private async Task SeedTicketAsync(Guid userId, DateTimeOffset expiresAt, DateTimeOffset? consumedAt = null)
    {
        using IServiceScope scope = _provider.CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        context.OAuthLoginTickets.Add(new OAuthLoginTicket
        {
            Id = EntityId.New(),
            UserId = userId,
            TicketHash = OAuthPkce.Hash(RawTicket),
            BindingHash = OAuthPkce.Hash(BindingToken),
            CreatedAt = Now.AddMinutes(-1),
            ExpiresAt = expiresAt,
            ConsumedAt = consumedAt,
        });

        await context.SaveChangesAsync();
    }

    private async Task<OAuthLoginTicket?> ConsumeTicketAsync(string ticketHash, string bindingHash)
    {
        using IServiceScope scope = _provider.CreateScope();
        IOAuthLoginRepository repository = scope.ServiceProvider.GetRequiredService<IOAuthLoginRepository>();

        return await repository.ConsumeTicketAsync(ticketHash, bindingHash, Now, CancellationToken.None);
    }

    private async Task<DateTimeOffset?> ReadTicketConsumedAtAsync()
    {
        using IServiceScope scope = _provider.CreateScope();
        IdentityDbContext context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        OAuthLoginTicket? ticket = await context.OAuthLoginTickets
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.TicketHash == OAuthPkce.Hash(RawTicket));

        return ticket?.ConsumedAt;
    }
}
