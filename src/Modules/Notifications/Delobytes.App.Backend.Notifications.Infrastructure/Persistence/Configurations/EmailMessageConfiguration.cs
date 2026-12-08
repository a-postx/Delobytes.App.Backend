using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Notifications.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Notifications.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for <see cref="EmailMessage"/>.
/// </summary>
public class EmailMessageConfiguration : IEntityTypeConfiguration<EmailMessage>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<EmailMessage> builder)
    {
        builder.ToTable("EmailMessages");

        builder.HasKey(m => m.Id);

        builder.Property(m => m.DedupeKey)
            .IsRequired()
            .HasMaxLength(80);

        builder.Property(m => m.Purpose)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(m => m.ToEmail)
            .IsRequired()
            .HasMaxLength(256);

        builder.Property(m => m.ToName)
            .HasMaxLength(200);

        builder.Property(m => m.TemplateData)
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property(m => m.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(16);

        builder.Property(m => m.AttemptCount)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(m => m.NextAttemptAt)
            .IsRequired();

        builder.Property(m => m.LastError)
            .HasMaxLength(1000);

        builder.Property(m => m.ProviderMessageId)
            .HasMaxLength(128);

        builder.Property(m => m.CreatedAt)
            .IsRequired();

        builder.Property(m => m.UpdatedAt)
            .IsRequired();

        builder.Property(m => m.SentAt)
            .IsRequired(false);

        builder.HasIndex(m => m.DedupeKey)
            .IsUnique();

        builder.HasIndex(m => m.NextAttemptAt)
            .HasFilter("\"Status\" IN ('Pending', 'Sending')")
            .HasDatabaseName("IX_EmailMessages_Due");
    }
}
