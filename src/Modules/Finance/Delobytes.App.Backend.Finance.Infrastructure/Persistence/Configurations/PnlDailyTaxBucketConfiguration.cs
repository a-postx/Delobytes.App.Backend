using Delobytes.App.Backend.Finance.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for <see cref="PnlDailyTaxBucket"/>.
/// </summary>
public class PnlDailyTaxBucketConfiguration : IEntityTypeConfiguration<PnlDailyTaxBucket>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PnlDailyTaxBucket> builder)
    {
        builder.ToTable("PnlDailyTaxBuckets");
        builder.HasKey(bucket => bucket.Id);

        builder.Property(bucket => bucket.ChannelId)
            .IsRequired();

        builder.Property(bucket => bucket.PeriodDate)
            .IsRequired();

        builder.Property(bucket => bucket.Currency)
            .IsRequired()
            .HasMaxLength(3);

        builder.Property(bucket => bucket.UsnRatePercent).HasPrecision(9, 4);
        builder.Property(bucket => bucket.VatRatePercent).HasPrecision(9, 4);
        builder.Property(bucket => bucket.RevenueAmount).HasPrecision(28, 10);
        builder.Property(bucket => bucket.VatAmount).HasPrecision(28, 10);
        builder.Property(bucket => bucket.UsnAmount).HasPrecision(28, 10);
        builder.Property(bucket => bucket.UpdatedAt).IsRequired();

        builder.HasIndex(
                "TenantId",
                nameof(PnlDailyTaxBucket.Currency),
                nameof(PnlDailyTaxBucket.PeriodDate),
                nameof(PnlDailyTaxBucket.ChannelId),
                nameof(PnlDailyTaxBucket.UsnRatePercent),
                nameof(PnlDailyTaxBucket.VatRatePercent))
            .IsUnique();
    }
}
