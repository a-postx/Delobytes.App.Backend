using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core entity type configuration for <see cref="OAuthLoginTicket"/>.
/// </summary>
public class OAuthLoginTicketConfiguration : IEntityTypeConfiguration<OAuthLoginTicket>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<OAuthLoginTicket> builder)
    {
        builder.ToTable("OAuthLoginTickets");

        builder.HasKey(ticket => ticket.Id);

        builder.Property(ticket => ticket.UserId)
            .IsRequired();

        builder.Property(ticket => ticket.TicketHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(ticket => ticket.BindingHash)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(ticket => ticket.CreatedAt)
            .IsRequired();

        builder.Property(ticket => ticket.ExpiresAt)
            .IsRequired();

        builder.Property(ticket => ticket.ConsumedAt)
            .IsRequired(false);

        // A ticket hash identifies exactly one login handoff.
        builder.HasIndex(ticket => ticket.TicketHash)
            .IsUnique();

        builder.HasIndex(ticket => ticket.ExpiresAt);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(ticket => ticket.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
