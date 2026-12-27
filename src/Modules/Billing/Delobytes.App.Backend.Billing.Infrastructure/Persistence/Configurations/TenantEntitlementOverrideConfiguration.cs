using Delobytes.App.Backend.Billing.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core configuration for <see cref="TenantEntitlementOverride"/>.
/// </summary>
public sealed class TenantEntitlementOverrideConfiguration : IEntityTypeConfiguration<TenantEntitlementOverride>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<TenantEntitlementOverride> builder)
    {
        builder.ToTable("TenantEntitlementOverrides");

        builder.HasKey(o => o.Id);

        builder.Property(o => o.TenantId).IsRequired();
        builder.Property(o => o.Reason).IsRequired().HasMaxLength(500);
        builder.Property(o => o.CreatedAt).IsRequired();
        builder.Property(o => o.UpdatedAt).IsRequired();

        builder.HasIndex(o => o.TenantId).IsUnique();
    }
}
