using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Products;

/// <summary>
/// Maps the uploaded rows of a product's canonical gallery to API DTOs.
/// </summary>
public static class ProductPhotoMapper
{
    /// <summary>
    /// Returns the product's gallery ordered by display order with URLs resolved.
    /// </summary>
    /// <param name="product">Product whose photos are mapped.</param>
    /// <param name="photoService">Public URL resolver of stored photos.</param>
    /// <returns>Response carrying the live photos.</returns>
    public static ProductPhotosResponse Map(Product product, IProductPhotoService photoService)
    {
        List<ProductPhotoDto> photos = product.Photos
            .Where(ph => ph.Status == ProductPhotoStatus.Uploaded)
            .OrderBy(ph => ph.DisplayOrder)
            .ThenBy(ph => ph.SizeVariant)
            .Select(ph => new ProductPhotoDto
            {
                Id = ph.Id,
                GroupId = ph.GroupId,
                DisplayOrder = ph.DisplayOrder,
                SizeVariant = ph.SizeVariant,
                Url = photoService.GetPublicUrl(ph.StorageKey),
                Width = ph.Width,
                Height = ph.Height,
            })
            .ToList();

        return new ProductPhotosResponse { Photos = photos };
    }
}

/// <summary>API response carrying the canonical gallery of a product.</summary>
public class ProductPhotosResponse
{
    /// <summary>Gets or sets the live photos ordered by display order.</summary>
    public List<ProductPhotoDto> Photos { get; set; } = new List<ProductPhotoDto>();
}
