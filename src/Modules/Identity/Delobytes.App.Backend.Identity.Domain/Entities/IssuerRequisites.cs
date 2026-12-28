using Delobytes.App.Backend.Contracts.Tenancy;

namespace Delobytes.App.Backend.Identity.Domain.Entities;

/// <summary>
/// Versioned requisites of the service issuer (seller). Rows are supplied by the operator
/// directly in the database; a new row with a later <see cref="ValidFrom"/> starts a new
/// version. Deliberately not tenant-scoped: the issuer is shared by every tenant.
/// </summary>
public class IssuerRequisites
{
    public Guid Id { get; set; }

    public IssuerLegalForm LegalForm { get; set; }

    public string LegalName { get; set; } = default!;

    public string? LegalNameShort { get; set; }

    public string Inn { get; set; } = default!;

    public string? Kpp { get; set; }

    public string? Ogrn { get; set; }

    public string? Ogrnip { get; set; }

    public string? LegalAddress { get; set; }

    public string? ActualAddress { get; set; }

    public string? DirectorName { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? BankName { get; set; }

    public string? BankAccount { get; set; }

    public string? Bik { get; set; }

    public string? CorrespondentAccount { get; set; }

    public decimal VatRatePercent { get; set; }

    public DateTimeOffset ValidFrom { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
