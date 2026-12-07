namespace Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;

/// <summary>
/// One card of the sales channel catalogue: the template plus the tenant's connection state.
/// </summary>
/// <remarks>
/// Everything here comes from Integrations alone. The Channel identifier is minted by Integrations
/// when the connection is created, so rendering the catalogue needs no call into Catalog.
/// </remarks>
public class CatalogCardDto
{
    public string TemplateCode { get; set; } = default!;

    public string DisplayName { get; set; } = default!;

    public string? Description { get; set; }

    public string? ApiVersion { get; set; }

    public Guid? ChannelId { get; set; }

    public Guid? ConnectionId { get; set; }

    public CatalogCardState State { get; set; }

    /// <summary>Last six characters of the key, everything else masked.</summary>
    public string? MaskedApiKey { get; set; }

    public string? CustomerName { get; set; }

    public string? CustomerLegalName { get; set; }

    public string? CustomerInn { get; set; }

    /// <summary>
    /// Non-secret account identifier stored for the connection (the Ozon Client ID). The UI prefills
    /// it when the key is replaced, so only the key has to be re-entered.
    /// </summary>
    public string? ClientId { get; set; }

    public DateTimeOffset? LastSyncAt { get; set; }
}
