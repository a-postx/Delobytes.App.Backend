namespace Delobytes.App.Backend.Contracts.Tenancy;

/// <summary>
/// Legal entity details of a tenant used to snapshot the buyer on billing documents.
/// </summary>
public sealed class TenantBillingProfile
{
    public string? LegalName { get; init; }

    public string? Inn { get; init; }

    public string? Kpp { get; init; }

    public string? Ogrn { get; init; }

    public string? Ogrnip { get; init; }

    public string? LegalAddress { get; init; }
}
