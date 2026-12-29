using Delobytes.App.Backend.Finance.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for <see cref="PnlExpenseCategory"/>.
/// </summary>
public class PnlExpenseCategoryConfiguration : IEntityTypeConfiguration<PnlExpenseCategory>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PnlExpenseCategory> builder)
    {
        builder.ToTable("PnlExpenseCategories");

        builder.HasKey(category => category.Id);

        builder.Property(category => category.Code)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(category => category.Name)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(category => category.IsSystem)
            .IsRequired();

        builder.Property(category => category.SortOrder)
            .IsRequired();

        builder.Property(category => category.CreatedAt)
            .IsRequired();

        builder.Property(category => category.UpdatedAt);

        builder.HasIndex("TenantId", nameof(PnlExpenseCategory.Code))
            .IsUnique();

        builder.HasIndex("TenantId", nameof(PnlExpenseCategory.SortOrder));
    }
}
