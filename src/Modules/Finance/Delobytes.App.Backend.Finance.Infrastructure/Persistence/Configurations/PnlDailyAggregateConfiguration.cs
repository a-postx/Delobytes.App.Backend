using Delobytes.App.Backend.Finance.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for <see cref="PnlDailyAggregate"/>.
/// </summary>
public class PnlDailyAggregateConfiguration : IEntityTypeConfiguration<PnlDailyAggregate>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PnlDailyAggregate> builder)
    {
        builder.ToTable("PnlDailyAggregates");
        builder.HasKey(aggregate => aggregate.Id);

        builder.Property(aggregate => aggregate.ChannelId)
            .IsRequired();

        builder.Property(aggregate => aggregate.PeriodDate)
            .IsRequired();

        builder.Property(aggregate => aggregate.Currency)
            .IsRequired()
            .HasMaxLength(3);

        builder.Property(aggregate => aggregate.RevenueAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.CommissionAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.AcquiringAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.DeliveryFeeAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.RefundAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.CompensationAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.PenaltyAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.NetRevenueAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.ProductionCostAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.EstimatedTax).HasPrecision(18, 6);
        builder.Property(aggregate => aggregate.Margin).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.MarginFromSalesAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.MarginWithoutSaleAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.TaxAdjustedMargin).HasPrecision(18, 6);
        builder.Property(aggregate => aggregate.ControlDifferenceAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.RevenueWithMarginAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.ProductionCostWithMarginAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.RevenueWithoutCostAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.NetRevenueWithMarginAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.NetRevenueWithoutCostAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.RevenueWithTaxAdjustedMarginAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.NetRevenueWithTaxAdjustedMarginAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.ProvisionalRevenueAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.OverdueRevenueAmount).HasPrecision(18, 2);
        builder.Property(aggregate => aggregate.ClosedWithExceptionRevenueAmount).HasPrecision(18, 2);

        builder.Property(aggregate => aggregate.CompletenessState)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(aggregate => aggregate.UpdatedAt)
            .IsRequired();

        builder.HasIndex("TenantId", nameof(PnlDailyAggregate.Currency), nameof(PnlDailyAggregate.PeriodDate), nameof(PnlDailyAggregate.ChannelId))
            .IsUnique();
    }
}
