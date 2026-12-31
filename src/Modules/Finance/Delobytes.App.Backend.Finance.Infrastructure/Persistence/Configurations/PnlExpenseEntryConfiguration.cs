using Delobytes.App.Backend.Finance.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Finance.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for <see cref="PnlExpenseEntry"/>.
/// </summary>
public class PnlExpenseEntryConfiguration : IEntityTypeConfiguration<PnlExpenseEntry>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<PnlExpenseEntry> builder)
    {
        builder.ToTable(
            "PnlExpenseEntries",
            table =>
            {
                table.HasCheckConstraint("CK_PnlExpenseEntries_AmountNonNegative", "\"Amount\" >= 0");
                table.HasCheckConstraint(
                    "CK_PnlExpenseEntries_PeriodOrder",
                    "\"PeriodFrom\" <= \"PeriodTo\"");
            });

        builder.HasKey(entry => entry.Id);

        builder.Property(entry => entry.CategoryId)
            .IsRequired();

        builder.Property(entry => entry.ChannelId);

        builder.Property(entry => entry.Amount)
            .HasPrecision(18, 6);

        builder.Property(entry => entry.Direction)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(entry => entry.Currency)
            .IsRequired()
            .HasMaxLength(3);

        builder.Property(entry => entry.DocumentDate)
            .IsRequired();

        builder.Property(entry => entry.PeriodFrom)
            .IsRequired();

        builder.Property(entry => entry.PeriodTo)
            .IsRequired();

        builder.Property(entry => entry.Source)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(entry => entry.ExternalEntryId)
            .HasMaxLength(64);

        builder.Property(entry => entry.ReportInstanceKey)
            .HasMaxLength(64);

        builder.Property(entry => entry.UnitNumber)
            .HasMaxLength(64);

        builder.Property(entry => entry.Description)
            .HasMaxLength(500);

        builder.Property(entry => entry.CreatedByUserId);
        builder.Property(entry => entry.UpdatedByUserId);

        builder.Property(entry => entry.CreatedAt)
            .IsRequired();

        builder.Property(entry => entry.UpdatedAt);

        builder.Property(entry => entry.SupersededByEntryId);
        builder.Property(entry => entry.SupersededAt);

        builder.HasOne<PnlExpenseCategory>()
            .WithMany()
            .HasForeignKey(entry => entry.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex("TenantId", nameof(PnlExpenseEntry.PeriodTo), nameof(PnlExpenseEntry.PeriodFrom))
            .HasFilter("\"SupersededByEntryId\" IS NULL");
        builder.HasIndex("TenantId", nameof(PnlExpenseEntry.CategoryId));
        builder.HasIndex("TenantId", nameof(PnlExpenseEntry.ChannelId));
        builder.HasIndex("TenantId", nameof(PnlExpenseEntry.ExternalEntryId))
            .HasFilter("\"ExternalEntryId\" IS NOT NULL AND \"SupersededByEntryId\" IS NULL");

        builder.HasIndex(
                "TenantId",
                nameof(PnlExpenseEntry.Source),
                nameof(PnlExpenseEntry.ChannelId),
                nameof(PnlExpenseEntry.ReportInstanceKey),
                nameof(PnlExpenseEntry.ExternalEntryId),
                nameof(PnlExpenseEntry.CategoryId))
            .HasDatabaseName("UX_PnlExpenseEntries_ImportIdentity")
            .IsUnique()
            .HasFilter("\"ExternalEntryId\" IS NOT NULL");

        builder.HasIndex(
                "TenantId",
                nameof(PnlExpenseEntry.Source),
                nameof(PnlExpenseEntry.ChannelId),
                nameof(PnlExpenseEntry.CategoryId),
                nameof(PnlExpenseEntry.ExternalEntryId))
            .HasDatabaseName("UX_PnlExpenseEntries_CurrentImportIdentity")
            .IsUnique()
            .HasFilter("\"ExternalEntryId\" IS NOT NULL AND \"SupersededByEntryId\" IS NULL");
    }
}
