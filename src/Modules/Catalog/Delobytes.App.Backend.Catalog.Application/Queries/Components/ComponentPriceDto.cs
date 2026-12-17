namespace Delobytes.App.Backend.Catalog.Application.Queries.Components;

/// <summary>
/// Active price version of a component as exposed to the client.
/// </summary>
public class ComponentPriceDto
{
    public Guid Id { get; set; }

    public decimal PricePerUnit { get; set; }

    /// <summary>Number of component units the price refers to.</summary>
    public decimal Quantity { get; set; }

    public Guid? SupplierId { get; set; }

    public string? SupplierName { get; set; }

    /// <summary>Compact supplier label for tables; the full name stays in <see cref="SupplierName"/>.</summary>
    public string? SupplierShortName { get; set; }

    /// <summary>Effective date in yyyy-MM-dd format.</summary>
    public string ValidFrom { get; set; } = default!;
}
