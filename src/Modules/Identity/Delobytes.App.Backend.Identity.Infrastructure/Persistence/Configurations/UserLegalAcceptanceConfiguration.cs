using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core configuration for <see cref="UserLegalAcceptance"/>.
/// </summary>
public class UserLegalAcceptanceConfiguration : IEntityTypeConfiguration<UserLegalAcceptance>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<UserLegalAcceptance> builder)
    {
        builder.ToTable("UserLegalAcceptances");

        builder.HasKey(acceptance => acceptance.Id);

        builder.Property(acceptance => acceptance.UserId).IsRequired();
        builder.Property(acceptance => acceptance.OfferVersion).IsRequired().HasMaxLength(32);
        builder.Property(acceptance => acceptance.PrivacyPolicyVersion).IsRequired().HasMaxLength(32);
        builder.Property(acceptance => acceptance.AcceptedAt).IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(acceptance => acceptance.UserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(acceptance => acceptance.UserId);
    }
}
