using Delobytes.App.Backend.Billing.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core configuration for <see cref="TenantPlanAssignment"/>.
/// </summary>
public sealed class TenantPlanAssignmentConfiguration : IEntityTypeConfiguration<TenantPlanAssignment>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<TenantPlanAssignment> builder)
    {
        builder.ToTable("TenantPlanAssignments");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.TenantId).IsRequired();
        builder.Property(a => a.Source).IsRequired().HasMaxLength(32);
        builder.Property(a => a.AssignedAt).IsRequired();
        builder.Property(a => a.UpdatedAt).IsRequired().HasDefaultValueSql("now()");
        builder.Property(a => a.Status).IsRequired().HasMaxLength(32).HasDefaultValue("Active");
        builder.Property(a => a.PeriodStart);
        builder.Property(a => a.PeriodEnd);

        builder.HasOne(a => a.Plan)
            .WithMany()
            .HasForeignKey(a => a.PlanId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => a.TenantId).IsUnique();
    }
}
