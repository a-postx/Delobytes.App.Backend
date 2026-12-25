using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Stores;
using Delobytes.App.Backend.Catalog.Application.Packing;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Errors;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.Products;

public class GetProductQuery : IRequest<GetProductResponse>
{
    public Guid Id { get; set; }
}

public class GetProductResponse
{
    public Guid Id { get; set; }

    /// <summary>Immutable product code issued by the numbering scheme.</summary>
    public string Code { get; set; } = default!;

    public string Sku { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public ProductStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public DateTimeOffset? ArchivedAt { get; set; }

    public DateTimeOffset? DeletionRequestedAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    // Placeholder for future marketplace import source — manual entry for now
    public string CreationSource { get; set; } = "Manual";

    public List<ProductBarcodeDto>? Barcodes { get; set; }

    public PackingUnitDto? PackingUnit { get; set; }

    public List<ProductPhotoDto>? Photos { get; set; }

    /// <summary>
    /// Links of this product to its external cards on sales channels (ChannelProduct).
    /// Empty/null means the product has no marketplace connections and is fully editable.
    /// </summary>
    public List<ProductChannelLinkDto>? ChannelLinks { get; set; }
}

public class GetProductQueryHandler : IRequestHandler<GetProductQuery, GetProductResponse>
{
    private readonly IProductReadStore _readStore;
    private readonly IProductPhotoService _photoService;

    public GetProductQueryHandler(IProductReadStore readStore, IProductPhotoService photoService)
    {
        _readStore = readStore;
        _photoService = photoService;
    }

    public async Task<GetProductResponse> Handle(GetProductQuery request, CancellationToken cancellationToken)
    {
        Product? product = await _readStore.GetProductCardAsync(request.Id, cancellationToken);

        if (product == null)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        return new GetProductResponse
        {
            Id = product.Id,
            Code = product.Code,
            Sku = product.Sku,
            Name = product.Name,
            Description = product.Description,
            Status = product.Status,
            CreatedAt = product.CreatedAt,
            UpdatedAt = product.UpdatedAt,
            ArchivedAt = product.ArchivedAt,
            DeletionRequestedAt = product.DeletionRequestedAt,
            DeletedAt = product.DeletedAt,
            Barcodes = product.Barcodes
                .Select(b => new ProductBarcodeDto
                {
                    Id = b.Id,
                    Value = b.Value,
                    IsDefault = b.IsDefault,
                })
                .ToList(),
            PackingUnit = ToPackingUnitDto(PackingUnitResolver.ResolveCanonical(product)),
            // The product's own gallery. Channel galleries live on ChannelProduct.Photos and are
            // exposed through ChannelLinks, so this list is canonical by construction.
            Photos = product.Photos
                .Where(ph => ph.Status == ProductPhotoStatus.Uploaded)
                .OrderBy(ph => ph.DisplayOrder)
                .ThenBy(ph => ph.SizeVariant)
                .Select(ph => new ProductPhotoDto
                {
                    Id = ph.Id,
                    GroupId = ph.GroupId,
                    DisplayOrder = ph.DisplayOrder,
                    SizeVariant = ph.SizeVariant,
                    Url = _photoService.GetPublicUrl(ph.StorageKey),
                    Width = ph.Width,
                    Height = ph.Height
                })
                .ToList(),
            // The identity of each link and the channel it points at. The channel-owned media
            // (barcodes, photos, dimensions) is not part of the card: the channels tab reads it
            // from GET products/{id}/channel-links when the user opens that tab, so a card open
            // does not pay for content nobody has asked to see yet.
            //
            // A null collection here therefore means "not loaded", not "the channel reported
            // none" — the same convention the product list already uses for these fields.
            ChannelLinks = product.ChannelProducts
                    .Select(cp => new ProductChannelLinkDto
                    {
                        ChannelId = cp.ChannelId,
                        ChannelName = cp.Channel.Name,
                        ChannelCode = cp.Channel.Code,
                        ExternalProductId = cp.ExternalProductId,
                        ExternalSku = cp.ExternalSku,
                        IsActive = cp.IsActive,
                        Status = cp.Status,
                        ExternalStatus = cp.ExternalStatus,
                        LastSyncedAt = cp.LastSyncedAt,
                        PackingUnit = null,
                        Barcodes = null,
                        Photos = null,
                    })
                    .ToList(),
        };
    }

    private static PackingUnitDto? ToPackingUnitDto(PackingUnit? unit)
    {
        if (unit == null)
        {
            return null;
        }

        return new PackingUnitDto
        {
            LengthCm = unit.LengthCm,
            WidthCm = unit.WidthCm,
            HeightCm = unit.HeightCm,
            WeightKg = unit.WeightKg,
        };
    }
}
