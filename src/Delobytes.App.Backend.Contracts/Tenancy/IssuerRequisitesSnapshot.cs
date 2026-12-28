namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Versioned issuer requisites used to snapshot the seller on billing documents and to serve
/// platform legal information.
/// </summary>
public sealed class IssuerRequisitesSnapshot
{
    public Guid Id { get; init; }

    public IssuerLegalForm LegalForm { get; init; }

    public string LegalName { get; init; } = string.Empty;

    public string? LegalNameShort { get; init; }

    public string Inn { get; init; } = string.Empty;

    public string? Kpp { get; init; }

    public string? Ogrn { get; init; }

    public string? Ogrnip { get; init; }

    public string? LegalAddress { get; init; }

    public string? ActualAddress { get; init; }

    public string? DirectorName { get; init; }

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string? BankName { get; init; }

    public string? BankAccount { get; init; }

    public string? Bik { get; init; }

    public string? CorrespondentAccount { get; init; }

    public decimal VatRatePercent { get; init; }

    public DateTimeOffset ValidFrom { get; init; }
}
