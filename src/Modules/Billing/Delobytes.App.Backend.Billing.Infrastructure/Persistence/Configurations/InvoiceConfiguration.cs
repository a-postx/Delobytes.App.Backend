using Delobytes.App.Backend.Billing.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core configuration for <see cref="Invoice"/>.
/// </summary>
public sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.ToTable("Invoices");

        builder.HasKey(invoice => invoice.Id);

        builder.Property(invoice => invoice.TenantId).IsRequired();
        builder.Property(invoice => invoice.Number).IsRequired().HasMaxLength(64);
        builder.Property(invoice => invoice.Status).IsRequired().HasMaxLength(32);
        builder.Property(invoice => invoice.PlanCode).IsRequired().HasMaxLength(64);
        builder.Property(invoice => invoice.PlanName).IsRequired().HasMaxLength(200);
        builder.Property(invoice => invoice.PeriodMonths).IsRequired();
        builder.Property(invoice => invoice.UnitPrice).HasPrecision(18, 2).IsRequired();
        builder.Property(invoice => invoice.Amount).HasPrecision(18, 2).IsRequired();
        builder.Property(invoice => invoice.VatRatePercent).HasPrecision(5, 2).IsRequired();
        builder.Property(invoice => invoice.VatAmount).HasPrecision(18, 2).IsRequired();
        builder.Property(invoice => invoice.Currency).IsRequired().HasMaxLength(3);
        builder.Property(invoice => invoice.BuyerSnapshotJson).IsRequired();
        builder.Property(invoice => invoice.SellerSnapshotJson).IsRequired();
        builder.Property(invoice => invoice.IssuedAt).IsRequired();
        builder.Property(invoice => invoice.DueAt).IsRequired();
        builder.Property(invoice => invoice.Actor).HasMaxLength(200);
        builder.Property(invoice => invoice.Comment).HasMaxLength(1000);
        builder.Property(invoice => invoice.CreatedAt).IsRequired();
        builder.Property(invoice => invoice.UpdatedAt).IsRequired();

        builder.HasOne(invoice => invoice.Plan)
            .WithMany()
            .HasForeignKey(invoice => invoice.PlanId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(invoice => invoice.Number).IsUnique();
        builder.HasIndex(invoice => invoice.TenantId);
        builder.HasIndex(invoice => invoice.Status);
        builder.HasIndex(invoice => new { invoice.TenantId, invoice.Status })
            .HasFilter("\"Status\" = 'Issued'")
            .IsUnique()
            .HasDatabaseName("IX_Invoices_OneOpenPerTenant");
    }
}
