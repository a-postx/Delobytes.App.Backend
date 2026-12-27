using Delobytes.App.Backend.Billing.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core configuration for <see cref="BillingSequence"/>.
/// </summary>
public sealed class BillingSequenceConfiguration : IEntityTypeConfiguration<BillingSequence>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<BillingSequence> builder)
    {
        builder.ToTable("BillingSequences");

        builder.HasKey(sequence => sequence.Name);
        builder.Property(sequence => sequence.Name).HasMaxLength(100).IsRequired();
        builder.Property(sequence => sequence.Value).IsRequired();
    }
}
