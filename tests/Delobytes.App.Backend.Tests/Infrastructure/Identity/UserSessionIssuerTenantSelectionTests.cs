using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Commands;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Application.Services;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

/// <summary>
/// Verifies that login selects only a membership in an active tenant, using the real membership
/// repository behind the session issuer.
/// </summary>
public class UserSessionIssuerTenantSelectionTests : IDisposable
{
    private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection;
    private readonly IdentityDbContext _context;
    private readonly User _user;
    private readonly Tenant _activeTenant;
    private readonly Tenant _inactiveTenant;

    public UserSessionIssuerTenantSelectionTests()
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

        _activeTenant = BuildTenant("Active Tenant", isActive: true);
        _inactiveTenant = BuildTenant("Inactive Tenant", isActive: false);

        _user = new User
        {
            Id = Guid.NewGuid(),
            ExternalId = "user@example.com",
            IdentityProvider = "Local",
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            CreatedAt = Start,
            IsActive = true,
            LastActiveTenantId = _inactiveTenant.Id,
        };

        _context.Users.Add(_user);
        _context.Tenants.AddRange(_activeTenant, _inactiveTenant);
        _context.TenantMemberships.AddRange(
            BuildMembership(_user.Id, _activeTenant.Id, Role.Manager),
            BuildMembership(_user.Id, _inactiveTenant.Id, Role.Administrator));
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task IssueAsync_LastActiveTenantInactive_SelectsActiveTenantInstead()
    {
        // Arrange
        Mock<ISessionService> sessionService = new();
        IssuedSession issued = new IssuedSession(Guid.NewGuid(), "refresh-token", Start.AddDays(30));
        sessionService
            .Setup(s => s.CreateAsync(_user.Id, _activeTenant.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(issued);

        Mock<IJwtTokenService> jwtTokenService = new();
        jwtTokenService
            .Setup(j => j.GenerateToken(_user.Id, _activeTenant.Id, Role.Manager, issued.SessionId))
            .Returns("jwt");

        UserSessionIssuer issuer = new UserSessionIssuer(
            new UserRepository(_context),
            new TenantMembershipRepository(_context),
            jwtTokenService.Object,
            sessionService.Object,
            TimeProvider.System);

        // Act
        LoginResponse response = await issuer.IssueAsync(_user, CancellationToken.None);

        // Assert
        response.TenantId.Should().Be(_activeTenant.Id);
        response.AccessToken.Should().Be("jwt");
        _user.LastActiveTenantId.Should().Be(_activeTenant.Id);
        sessionService.Verify(
            s => s.CreateAsync(_user.Id, _inactiveTenant.Id, It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task IssueAsync_OnlyInactiveTenantMembership_IssuesSetupSessionWithoutTenant()
    {
        // Arrange: the only membership belongs to an inactive tenant.
        TenantMembership activeMembership = await _context.TenantMemberships
            .SingleAsync(membership => membership.TenantId == _activeTenant.Id);
        activeMembership.IsActive = false;
        await _context.SaveChangesAsync();

        Mock<ISessionService> sessionService = new();
        IssuedSession issued = new IssuedSession(Guid.NewGuid(), "refresh-token", Start.AddDays(30));
        sessionService
            .Setup(s => s.CreateAsync(_user.Id, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(issued);

        Mock<IJwtTokenService> jwtTokenService = new();
        jwtTokenService
            .Setup(j => j.GenerateToken(_user.Id, null, null, issued.SessionId))
            .Returns("setup-jwt");

        UserSessionIssuer issuer = new UserSessionIssuer(
            new UserRepository(_context),
            new TenantMembershipRepository(_context),
            jwtTokenService.Object,
            sessionService.Object,
            TimeProvider.System);

        // Act
        LoginResponse response = await issuer.IssueAsync(_user, CancellationToken.None);

        // Assert
        response.TenantId.Should().BeNull();
        response.RequiresTenantSetup.Should().BeTrue();
        response.AccessToken.Should().Be("setup-jwt");
        sessionService.Verify(s => s.CreateAsync(_user.Id, null, It.IsAny<CancellationToken>()), Times.Once);
        sessionService.Verify(
            s => s.CreateAsync(_user.Id, _inactiveTenant.Id, It.IsAny<CancellationToken>()),
            Times.Never);
        jwtTokenService.Verify(j => j.GenerateToken(_user.Id, null, null, issued.SessionId), Times.Once);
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
