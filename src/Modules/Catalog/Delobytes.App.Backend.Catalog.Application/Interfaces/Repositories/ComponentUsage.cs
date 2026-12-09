namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

/// <summary>
/// A product whose composition currently includes the component. Carried to the caller so that the
/// refusal to archive a component can name the products the user has to clean up first.
/// </summary>
/// <param name="ProductId">Identifier of the product using the component.</param>
/// <param name="ProductName">Product name as displayed in the catalog.</param>
public sealed record ComponentUsage(Guid ProductId, string ProductName);
