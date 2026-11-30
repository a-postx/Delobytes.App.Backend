using Delobytes.App.Backend.Catalog.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Configurations;

public class ProductDirectCostConfiguration : IEntityTypeConfiguration<ProductDirectCost>
{
    public void Configure(EntityTypeBuilder<ProductDirectCost> builder)
    {
        builder.ToTable("ProductDirectCosts");

        builder.HasKey(cost => cost.Id);
        builder.Property(cost => cost.ProductId).IsRequired();
        builder.Property(cost => cost.AmountPerUnit).HasPrecision(18, 4).IsRequired();
        builder.Property(cost => cost.ValidFrom).IsRequired();

        // Null means "still in force"; the effective-date lookup bounds it from above.
        builder.Property(cost => cost.ValidTo);
        builder.Property(cost => cost.CreatedAt).IsRequired();
        builder.Property(cost => cost.UpdatedAt);

        // One date, one version. Deliberately unfiltered on ValidTo: a closed version still occupies
        // its ValidFrom, so re-entering a figure on the same day must correct the existing row
        // instead of appending a second one the tie-break would have to arbitrate.
        builder.HasIndex("TenantId", nameof(ProductDirectCost.ProductId), nameof(ProductDirectCost.ValidFrom))
            .IsUnique()
            .HasDatabaseName("IX_ProductDirectCosts_TenantId_ProductId_ValidFrom");

        builder.HasIndex(cost => new { cost.ProductId, cost.ValidTo });

        builder.HasOne(cost => cost.Product)
            .WithMany(product => product.DirectCosts)
            .HasForeignKey(cost => cost.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
