namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Legal entity details of a tenant used to snapshot the buyer on billing documents.
/// </summary>
public sealed class TenantBillingProfile
{
    public string? LegalName { get; init; }

    public string? LegalNameShort { get; init; }

    public string? Inn { get; init; }

    public string? Kpp { get; init; }

    public string? Ogrn { get; init; }

    public string? LegalAddress { get; init; }

    public string? ActualAddress { get; init; }

    public string? DirectorName { get; init; }

    public string? Phone { get; init; }

    public string? Email { get; init; }

    public string? BankAccount { get; init; }

    public string? BankName { get; init; }

    public string? Bik { get; init; }

    public string? CorrespondentAccount { get; init; }
}
