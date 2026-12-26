using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Application.Models;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

/// <summary>
/// Verifies that token validation reads the user, membership and tenant state in one snapshot query.
/// </summary>
public class UserRepositoryAuthorizationSnapshotTests
{
    private static IdentityDbContext BuildContext()
    {
        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase("identity-authorization-snapshot-" + Guid.NewGuid())
            .Options;

        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.Setup(t => t.TenantId).Returns((Guid?)null);

        return new IdentityDbContext(options, tenantContext.Object);
    }

    private static User BuildUser(Guid userId, bool isActive = true, DateTimeOffset? tokensValidAfter = null)
    {
        return new User
        {
            Id = userId,
            Email = "user@example.com",
            NormalizedEmail = "user@example.com",
            ExternalId = "ext-1",
            IdentityProvider = "Local",
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            IsActive = isActive,
            TokensValidAfter = tokensValidAfter,
        };
    }

    private static Tenant BuildTenant(Guid tenantId, bool isActive = true)
    {
        return new Tenant
        {
            Id = tenantId,
            Name = "Tenant",
            CreatedAt = DateTimeOffset.UtcNow,
            IsActive = isActive,
        };
    }

    private static TenantMembership BuildMembership(
        Guid userId,
        Guid tenantId,
        Role role = Role.Manager,
        bool isActive = true)
    {
        return new TenantMembership
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TenantId = tenantId,
            Role = role,
            CreatedAt = DateTimeOffset.UtcNow,
            IsActive = isActive,
        };
    }

    [Fact]
    public async Task FindAuthorizationSnapshotAsync_ActiveMembership_ReturnsUserAndMembershipState()
    {
        using IdentityDbContext context = BuildContext();
        Guid userId = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        DateTimeOffset tokensValidAfter = DateTimeOffset.UtcNow.AddMinutes(-10);

        context.Users.Add(BuildUser(userId, tokensValidAfter: tokensValidAfter));
        context.Tenants.Add(BuildTenant(tenantId));
        context.TenantMemberships.Add(BuildMembership(userId, tenantId, Role.Administrator));
        await context.SaveChangesAsync();

        UserRepository repository = new UserRepository(context);

        UserAuthorizationSnapshot? snapshot = await repository.FindAuthorizationSnapshotAsync(
            userId,
            tenantId,
            CancellationToken.None);

        snapshot.Should().NotBeNull();
        snapshot!.UserIsActive.Should().BeTrue();
        snapshot.TokensValidAfter.Should().Be(tokensValidAfter);
        snapshot.MembershipIsActive.Should().BeTrue();
        snapshot.Role.Should().Be(Role.Administrator);
        snapshot.TenantIsActive.Should().BeTrue();
    }

    [Fact]
    public async Task FindAuthorizationSnapshotAsync_MissingUser_ReturnsNull()
    {
        using IdentityDbContext context = BuildContext();
        UserRepository repository = new UserRepository(context);

        UserAuthorizationSnapshot? snapshot = await repository.FindAuthorizationSnapshotAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            CancellationToken.None);

        snapshot.Should().BeNull();
    }

    [Fact]
    public async Task FindAuthorizationSnapshotAsync_InactiveMembership_ReportsNoActiveMembership()
    {
        using IdentityDbContext context = BuildContext();
        Guid userId = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();

        context.Users.Add(BuildUser(userId));
        context.Tenants.Add(BuildTenant(tenantId));
        context.TenantMemberships.Add(BuildMembership(userId, tenantId, Role.Manager, isActive: false));
        await context.SaveChangesAsync();

        UserRepository repository = new UserRepository(context);

        UserAuthorizationSnapshot? snapshot = await repository.FindAuthorizationSnapshotAsync(
            userId,
            tenantId,
            CancellationToken.None);

        snapshot.Should().NotBeNull();
        snapshot!.MembershipIsActive.Should().BeFalse();
        snapshot.Role.Should().BeNull();
        snapshot.TenantIsActive.Should().BeFalse();
    }

    [Fact]
    public async Task FindAuthorizationSnapshotAsync_InactiveTenant_ReportsInactiveTenant()
    {
        using IdentityDbContext context = BuildContext();
        Guid userId = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();

        context.Users.Add(BuildUser(userId));
        context.Tenants.Add(BuildTenant(tenantId, isActive: false));
        context.TenantMemberships.Add(BuildMembership(userId, tenantId, Role.Manager));
        await context.SaveChangesAsync();

        UserRepository repository = new UserRepository(context);

        UserAuthorizationSnapshot? snapshot = await repository.FindAuthorizationSnapshotAsync(
            userId,
            tenantId,
            CancellationToken.None);

        snapshot.Should().NotBeNull();
        snapshot!.MembershipIsActive.Should().BeTrue();
        snapshot.Role.Should().Be(Role.Manager);
        snapshot.TenantIsActive.Should().BeFalse();
    }

    [Fact]
    public async Task FindAuthorizationSnapshotAsync_NullTenant_ReturnsUserStateOnly()
    {
        using IdentityDbContext context = BuildContext();
        Guid userId = Guid.NewGuid();

        context.Users.Add(BuildUser(userId));
        await context.SaveChangesAsync();

        UserRepository repository = new UserRepository(context);

        UserAuthorizationSnapshot? snapshot = await repository.FindAuthorizationSnapshotAsync(
            userId,
            null,
            CancellationToken.None);

        snapshot.Should().NotBeNull();
        snapshot!.UserIsActive.Should().BeTrue();
        snapshot.MembershipIsActive.Should().BeFalse();
        snapshot.Role.Should().BeNull();
    }
}
