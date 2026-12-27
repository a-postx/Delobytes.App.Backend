using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Errors;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

/// <summary>
/// Verifies that membership lookups ignore memberships in inactive tenants, so an inactive
/// tenant can never be selected for login or tenant switching.
/// </summary>
public class TenantMembershipRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection;
    private readonly IdentityDbContext _context;
    private readonly User _user;
    private readonly Tenant _activeTenant;
    private readonly Tenant _inactiveTenant;

    public TenantMembershipRepositoryTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        Mock<ITenantContext> tenantContext = new();
        tenantContext.Setup(context => context.TenantId).Returns((Guid?)null);

        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new SqliteIdentityDbContext(options, tenantContext.Object);
        _context.Database.EnsureCreated();

        _user = new User
        {
            Id = Guid.NewGuid(),
            ExternalId = "user@example.com",
            IdentityProvider = "Local",
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            CreatedAt = Start,
            IsActive = true,
        };

        _activeTenant = BuildTenant("Active Tenant", isActive: true);
        _inactiveTenant = BuildTenant("Inactive Tenant", isActive: false);

        _context.Users.Add(_user);
        _context.Tenants.AddRange(_activeTenant, _inactiveTenant);
        _context.TenantMemberships.AddRange(
            BuildMembership(_user.Id, _activeTenant.Id, Role.Administrator),
            BuildMembership(_user.Id, _inactiveTenant.Id, Role.Manager));
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task GetActiveByUserAsync_ExcludesInactiveTenants()
    {
        // Arrange
        TenantMembershipRepository repository = new TenantMembershipRepository(_context);

        // Act
        IReadOnlyList<TenantMembership> memberships = await repository.GetActiveByUserAsync(
            _user.Id,
            CancellationToken.None);

        // Assert
        memberships.Should().ContainSingle();
        memberships[0].TenantId.Should().Be(_activeTenant.Id);
    }

    [Fact]
    public async Task FindActiveByUserAndTenantAsync_InactiveTenant_ReturnsNull()
    {
        // Arrange
        TenantMembershipRepository repository = new TenantMembershipRepository(_context);

        // Act
        TenantMembership? membership = await repository.FindActiveByUserAndTenantAsync(
            _user.Id,
            _inactiveTenant.Id,
            CancellationToken.None);

        // Assert
        membership.Should().BeNull();
    }

    [Fact]
    public async Task FindActiveByUserAndTenantAsync_ActiveTenant_ReturnsMembership()
    {
        // Arrange
        TenantMembershipRepository repository = new TenantMembershipRepository(_context);

        // Act
        TenantMembership? membership = await repository.FindActiveByUserAndTenantAsync(
            _user.Id,
            _activeTenant.Id,
            CancellationToken.None);

        // Assert
        membership.Should().NotBeNull();
        membership!.TenantId.Should().Be(_activeTenant.Id);
    }

    [Fact]
    public async Task SwitchTenant_ToInactiveTenant_ThrowsMembershipNotFoundWithoutChangingSession()
    {
        // Arrange
        TenantMembershipRepository repository = new TenantMembershipRepository(_context);
        Mock<ISessionService> sessionService = new();
        Mock<IJwtTokenService> jwtTokenService = new();
        SwitchTenantCommandHandler handler = new SwitchTenantCommandHandler(
            repository,
            Mock.Of<IUserRepository>(),
            sessionService.Object,
            jwtTokenService.Object,
            Mock.Of<IIdentityTransactionFactory>());
        SwitchTenantCommand command = new SwitchTenantCommand
        {
            UserId = _user.Id,
            TargetTenantId = _inactiveTenant.Id,
            SessionId = Guid.NewGuid(),
        };

        // Act
        Func<Task> act = () => handler.Handle(command, CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(IdentityErrorCodes.MembershipNotFound);
        _user.LastActiveTenantId.Should().BeNull();
        sessionService.Verify(
            s => s.ChangeTenantAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        jwtTokenService.Verify(
            j => j.GenerateToken(It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<Role?>()),
            Times.Never);
        jwtTokenService.Verify(
            j => j.GenerateToken(It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<Role?>(), It.IsAny<Guid?>()),
            Times.Never);
    }

    private static Tenant BuildTenant(string name, bool isActive)
    {
        return new Tenant
        {
            Id = Guid.NewGuid(),
            Name = name,
            CreatedAt = Start,
            IsActive = isActive,
        };
    }

    private static TenantMembership BuildMembership(Guid userId, Guid tenantId, Role role)
    {
        return new TenantMembership
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = tenantId,
            Role = role,
            CreatedAt = Start,
            IsActive = true,
        };
    }
}
