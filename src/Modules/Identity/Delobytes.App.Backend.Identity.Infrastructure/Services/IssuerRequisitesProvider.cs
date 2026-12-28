using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Domain.Entities;
using Delobytes.App.Backend.Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Delobytes.App.Backend.Identity.Infrastructure.Services;

/// <summary>
/// Reads the effective issuer requisites version from the Identity database.
/// </summary>
public class IssuerRequisitesProvider : IIssuerRequisitesProvider
{
    private readonly IdentityDbContext _context;

    public IssuerRequisitesProvider(IdentityDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc/>
    public async Task<IssuerRequisitesSnapshot?> GetActiveAsync(
        DateTimeOffset at,
        CancellationToken cancellationToken)
    {
        IssuerRequisites? requisites = await _context.IssuerRequisites
            .AsNoTracking()
            .Where(row => row.ValidFrom <= at)
            .OrderByDescending(row => row.ValidFrom)
            .FirstOrDefaultAsync(cancellationToken);

        if (requisites is null)
        {
            return null;
        }

        return new IssuerRequisitesSnapshot
        {
            Id = requisites.Id,
            LegalForm = requisites.LegalForm,
            LegalName = requisites.LegalName,
            LegalNameShort = requisites.LegalNameShort,
            Inn = requisites.Inn,
            Kpp = requisites.Kpp,
            Ogrn = requisites.Ogrn,
            Ogrnip = requisites.Ogrnip,
            LegalAddress = requisites.LegalAddress,
            ActualAddress = requisites.ActualAddress,
            DirectorName = requisites.DirectorName,
            Phone = requisites.Phone,
            Email = requisites.Email,
            BankName = requisites.BankName,
            BankAccount = requisites.BankAccount,
            Bik = requisites.Bik,
            CorrespondentAccount = requisites.CorrespondentAccount,
            VatRatePercent = requisites.VatRatePercent,
            ValidFrom = requisites.ValidFrom,
        };
    }
}
