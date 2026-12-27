using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for <see cref="UserSession"/>.
/// </summary>
public class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("UserSessions");

        builder.HasKey(session => session.Id);

        builder.Property(session => session.UserId)
            .IsRequired();

        builder.Property(session => session.TenantId)
            .IsRequired(false);

        builder.Property(session => session.CreatedAt)
            .IsRequired();

        builder.Property(session => session.LastUsedAt)
            .IsRequired();

        builder.Property(session => session.ExpiresAt)
            .IsRequired();

        builder.Property(session => session.AbsoluteExpiresAt)
            .IsRequired();

        builder.Property(session => session.RevokedAt)
            .IsRequired(false);

        builder.Property(session => session.RevokedReason)
            .HasMaxLength(64);

        builder.Property(session => session.UserAgent)
            .HasMaxLength(512);

        builder.Property(session => session.IpAddress)
            .HasMaxLength(64);

        builder.HasIndex(session => new { session.UserId, session.RevokedAt, session.ExpiresAt })
            .HasDatabaseName("IX_UserSessions_UserId_Active");

        builder.HasIndex(session => session.ExpiresAt);

        builder.HasIndex(session => session.RevokedAt)
            .HasFilter("\"RevokedAt\" IS NOT NULL")
            .HasDatabaseName("IX_UserSessions_RevokedAt");

        builder.HasOne(session => session.User)
            .WithMany()
            .HasForeignKey(session => session.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
