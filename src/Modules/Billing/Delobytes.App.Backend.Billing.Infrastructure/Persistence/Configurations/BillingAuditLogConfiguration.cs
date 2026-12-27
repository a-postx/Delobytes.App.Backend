using Delobytes.App.Backend.Billing.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Billing.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core configuration for <see cref="BillingAuditLog"/>.
/// </summary>
public sealed class BillingAuditLogConfiguration : IEntityTypeConfiguration<BillingAuditLog>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<BillingAuditLog> builder)
    {
        builder.ToTable("BillingAuditLogs");

        builder.HasKey(log => log.Id);

        builder.Property(log => log.TenantId).IsRequired();
        builder.Property(log => log.OccurredAt).IsRequired();
        builder.Property(log => log.ActorType).IsRequired().HasMaxLength(32);
        builder.Property(log => log.Actor).IsRequired().HasMaxLength(200);
        builder.Property(log => log.Action).IsRequired().HasMaxLength(100);
        builder.Property(log => log.EntityType).IsRequired().HasMaxLength(64);
        builder.Property(log => log.Details);

        builder.HasIndex(log => log.TenantId);
        builder.HasIndex(log => log.OccurredAt);
    }
}
