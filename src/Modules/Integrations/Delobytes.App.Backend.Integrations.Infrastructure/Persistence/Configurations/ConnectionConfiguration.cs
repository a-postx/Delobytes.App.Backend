using Delobytes.App.Backend.Integrations.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Integrations.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for Connection.
/// </summary>
public class ConnectionConfiguration : IEntityTypeConfiguration<Connection>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Connection> builder)
    {
        builder.ToTable("Connections");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.ChannelId)
            .IsRequired();

        builder.Property(c => c.Name)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(c => c.ApiKey)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(c => c.ApiSecret)
            .HasMaxLength(500);

        builder.Property(c => c.Settings)
            .HasColumnType("text");

        builder.Property(c => c.CustomerName)
            .HasMaxLength(500);

        builder.Property(c => c.CustomerLegalName)
            .HasMaxLength(500);

        builder.Property(c => c.CustomerInn)
            .HasMaxLength(50);

        builder.Property(c => c.Status)
            .IsRequired()
            .HasConversion<int>();

        builder.Property(c => c.LastSyncAt);

        builder.Property(c => c.ConsecutiveCredentialRejections)
            .HasDefaultValue(0);

        builder.Property(c => c.CreatedAt)
            .IsRequired();

        builder.Property(c => c.UpdatedAt);

        // Derived from Status; not a column, so EF must not try to materialize it.
        builder.Ignore(c => c.IsActive);

        builder.HasIndex(c => c.ChannelId);
        builder.HasIndex(c => c.SystemChannelTemplateId);
        builder.HasIndex(c => c.Status);
        builder.HasIndex(c => c.LastSyncAt);

        // One live (active or being provisioned) connection per channel. Enforced in the database
        // because the handler's read-then-write check is a race: two concurrent connects both see no
        // live row and both insert, which would make one channel report two credential instances.
        builder.HasIndex("TenantId", nameof(Connection.ChannelId))
            .IsUnique()
            .HasFilter("\"Status\" IN (0, 1)")
            .HasDatabaseName("IX_Connections_TenantId_ChannelId_Active");

        // A channel card equals a marketplace, so a tenant has at most one live connection per
        // template. Filtered on live statuses: an inactive row is history and may coexist.
        builder.HasIndex("TenantId", nameof(Connection.SystemChannelTemplateId))
            .IsUnique()
            .HasFilter("\"Status\" IN (0, 1)")
            .HasDatabaseName("IX_Connections_TenantId_SystemChannelTemplateId");

        builder.HasOne(c => c.SystemChannelTemplate)
            .WithMany(s => s.Connections)
            .HasForeignKey(c => c.SystemChannelTemplateId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
