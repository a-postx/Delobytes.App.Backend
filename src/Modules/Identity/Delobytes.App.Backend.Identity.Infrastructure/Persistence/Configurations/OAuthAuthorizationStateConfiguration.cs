using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for <see cref="OAuthAuthorizationState"/>.
/// </summary>
public class OAuthAuthorizationStateConfiguration : IEntityTypeConfiguration<OAuthAuthorizationState>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<OAuthAuthorizationState> builder)
    {
        builder.ToTable("OAuthAuthorizationStates");

        builder.HasKey(state => state.Id);

        builder.Property(state => state.StateHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(state => state.Provider)
            .IsRequired()
            .HasMaxLength(32);

        builder.Property(state => state.RedirectUri)
            .IsRequired()
            .HasMaxLength(512);

        builder.Property(state => state.CodeVerifier)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(state => state.BindingHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(state => state.CreatedAt)
            .IsRequired();

        builder.Property(state => state.ExpiresAt)
            .IsRequired();

        builder.Property(state => state.ConsumedAt)
            .IsRequired(false);

        // A state hash identifies exactly one pending login.
        builder.HasIndex(state => state.StateHash)
            .IsUnique();

        builder.HasIndex(state => state.ExpiresAt);
    }
}
