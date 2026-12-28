using Delobytes.App.Backend.Identity.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Delobytes.App.Backend.Identity.Infrastructure.Persistence.Configurations;

/// <summary>
/// EF Core configuration for <see cref="IssuerRequisites"/>.
/// </summary>
public class IssuerRequisitesConfiguration : IEntityTypeConfiguration<IssuerRequisites>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<IssuerRequisites> builder)
    {
        builder.ToTable("IssuerRequisites");

        builder.HasKey(requisites => requisites.Id);

        builder.Property(requisites => requisites.LegalForm).IsRequired();
        builder.Property(requisites => requisites.LegalName).IsRequired().HasMaxLength(500);
        builder.Property(requisites => requisites.LegalNameShort).HasMaxLength(500);
        builder.Property(requisites => requisites.Inn).IsRequired().HasMaxLength(12);
        builder.Property(requisites => requisites.Kpp).HasMaxLength(9);
        builder.Property(requisites => requisites.Ogrn).HasMaxLength(13);
        builder.Property(requisites => requisites.Ogrnip).HasMaxLength(15);
        builder.Property(requisites => requisites.LegalAddress).HasMaxLength(500);
        builder.Property(requisites => requisites.ActualAddress).HasMaxLength(500);
        builder.Property(requisites => requisites.DirectorName).HasMaxLength(200);
        builder.Property(requisites => requisites.Phone).HasMaxLength(50);
        builder.Property(requisites => requisites.Email).HasMaxLength(256);
        builder.Property(requisites => requisites.BankName).HasMaxLength(300);
        builder.Property(requisites => requisites.BankAccount).HasMaxLength(20);
        builder.Property(requisites => requisites.Bik).HasMaxLength(9);
        builder.Property(requisites => requisites.CorrespondentAccount).HasMaxLength(20);
        builder.Property(requisites => requisites.VatRatePercent).HasPrecision(5, 2).IsRequired();
        builder.Property(requisites => requisites.ValidFrom).IsRequired();
        builder.Property(requisites => requisites.CreatedAt).IsRequired().HasDefaultValueSql("now()");

        builder.HasIndex(requisites => requisites.ValidFrom)
            .IsUnique()
            .HasDatabaseName("IX_IssuerRequisites_ValidFrom");
    }
}
