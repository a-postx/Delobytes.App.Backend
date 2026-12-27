using Delobytes.App.Backend.Billing.Domain.Entities;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence;

/// <summary>
/// EF Core DbContext for the Billing module.
/// </summary>
public class BillingDbContext : TenantScopedDbContext
{
    public BillingDbContext(DbContextOptions<BillingDbContext> options, ITenantContext tenantContext)
        : base(options, tenantContext)
    {
    }

    public DbSet<Plan> Plans => Set<Plan>();

    public DbSet<TenantPlanAssignment> TenantPlanAssignments => Set<TenantPlanAssignment>();

    public DbSet<TenantEntitlementOverride> TenantEntitlementOverrides => Set<TenantEntitlementOverride>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<BillingAuditLog> BillingAuditLogs => Set<BillingAuditLog>();

    public DbSet<BillingSequence> BillingSequences => Set<BillingSequence>();

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema("billing");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BillingDbContext).Assembly);

        ApplyTenantQueryFilters(modelBuilder);
    }
}
