using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence;

/// <summary>
/// EF Core DbContext for the Identity module.
/// </summary>
public class IdentityDbContext : TenantScopedDbContext
{
    /// <param name="options">DbContext options.</param>
    /// <param name="tenantContext">Tenant context for query filtering.</param>
    public IdentityDbContext(DbContextOptions<IdentityDbContext> options, ITenantContext tenantContext)
        : base(options, tenantContext)
    {
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<User> Users => Set<User>();

    public DbSet<TenantMembership> TenantMemberships => Set<TenantMembership>();

    public DbSet<Invitation> Invitations => Set<Invitation>();

    public DbSet<TenantTaxProfile> TenantTaxProfiles => Set<TenantTaxProfile>();

    public DbSet<IssuerRequisites> IssuerRequisites => Set<IssuerRequisites>();

    public DbSet<UserLegalAcceptance> UserLegalAcceptances => Set<UserLegalAcceptance>();

    public DbSet<UserToken> UserTokens => Set<UserToken>();

    public DbSet<OAuthAuthorizationState> OAuthAuthorizationStates => Set<OAuthAuthorizationState>();

    public DbSet<OAuthLoginTicket> OAuthLoginTickets => Set<OAuthLoginTicket>();

    public DbSet<UserSession> UserSessions => Set<UserSession>();

    public DbSet<UserRefreshToken> UserRefreshTokens => Set<UserRefreshToken>();

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Schema isolation for Identity module
        modelBuilder.HasDefaultSchema("identity");

        // Apply all entity type configurations from this assembly
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);

        ApplyTenantQueryFilters(modelBuilder);
    }

    // Invitation is deliberately exempted: AcceptInvitationCommandHandler loads it via
    // FindByTokenAsync's IgnoreQueryFilters() and legitimately modifies it (IsAccepted,
    // AcceptedAt, AcceptedByUserId) while the accepting user's current tenant context is some
    // OTHER tenant (or none at all) -- that is the whole mechanism by which a user gains access
    // to a tenant they are not yet a member of.
    protected override bool IsExemptFromCrossTenantValidation(EntityEntry entry)
    {
        return entry.Entity is Invitation && entry.State == EntityState.Modified;
    }
}
