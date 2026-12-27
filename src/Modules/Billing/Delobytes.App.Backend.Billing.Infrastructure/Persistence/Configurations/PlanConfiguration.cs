using Delobytes.App.Backend.Billing.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core configuration for <see cref="Plan"/>.
/// </summary>
public sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Plan> builder)
    {
        builder.ToTable("Plans");

        builder.HasKey(p => p.Id);

        builder.Property(p => p.Code).IsRequired().HasMaxLength(64);
        builder.Property(p => p.Name).IsRequired().HasMaxLength(200);
        builder.Property(p => p.Description).HasMaxLength(1000);
        builder.Property(p => p.IsPublic).IsRequired();
        builder.Property(p => p.Price).HasPrecision(18, 2).IsRequired().HasDefaultValue(0m);
        builder.Property(p => p.Currency).IsRequired().HasMaxLength(3).HasDefaultValue("RUB");
        builder.Property(p => p.BillingPeriodMonths).IsRequired().HasDefaultValue(1);
        builder.Property(p => p.MaxBackgroundJobsParallelism).IsRequired();
        builder.Property(p => p.CreatedAt).IsRequired();
        builder.Property(p => p.UpdatedAt).IsRequired();

        builder.HasIndex(p => p.Code).IsUnique();
    }
}
