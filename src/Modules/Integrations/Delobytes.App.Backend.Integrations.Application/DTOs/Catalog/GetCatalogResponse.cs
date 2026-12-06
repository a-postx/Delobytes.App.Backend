namespace Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;

public class GetCatalogResponse
{
    public List<CatalogCardDto> Items { get; set; } = new();
}
