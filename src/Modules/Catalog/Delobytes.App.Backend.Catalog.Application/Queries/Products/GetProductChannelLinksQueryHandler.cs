using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Packing;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Errors;
using MediatR;

namespace Delobytes.App.Backend.Catalog.Application.Queries.Products;

/// <summary>
/// Requests the channel-owned content of a product's marketplace cards: barcodes, photos and the
/// dimensions each channel reports.
/// </summary>
/// <remarks>
/// Read on demand, when the channels tab is opened. The product card itself carries only the
/// identity of each link, so opening the card never pays for content the user has not asked to see.
/// </remarks>
public class GetProductChannelLinksQuery : IRequest<GetProductChannelLinksResponse>
{
    /// <summary>Gets or sets the product whose links are read.</summary>
    public Guid ProductId { get; set; }
}

/// <summary>
/// The links of one product, each with the content the channel reported for its card.
/// </summary>
public class GetProductChannelLinksResponse
{
    /// <summary>Gets or sets the links, ordered by channel name.</summary>
    public List<ProductChannelLinkDto> Items { get; set; } = new();
}

/// <summary>
/// Handles <see cref="GetProductChannelLinksQuery"/>: one read of the product with its channel
/// links, their barcodes, their photos and the packing units the link dimensions resolve from.
/// </summary>
public class GetProductChannelLinksQueryHandler
    : IRequestHandler<GetProductChannelLinksQuery, GetProductChannelLinksResponse>
{
    private readonly IProductRepository _repository;
    private readonly IProductPhotoService _photoService;

    /// <summary>
    /// Initializes a new instance of the <see cref="GetProductChannelLinksQueryHandler"/> class.
    /// </summary>
    /// <param name="repository">Product repository.</param>
    /// <param name="photoService">Public URL resolver of stored photos.</param>
    public GetProductChannelLinksQueryHandler(
        IProductRepository repository,
        IProductPhotoService photoService)
    {
        _repository = repository;
        _photoService = photoService;
    }

    /// <inheritdoc/>
    public async Task<GetProductChannelLinksResponse> Handle(
        GetProductChannelLinksQuery request,
        CancellationToken cancellationToken)
    {
        Product? product = await _repository.GetWithChannelLinkDetailsAsync(request.ProductId, cancellationToken);

        if (product == null)
        {
            throw new AppException(CatalogErrorCodes.ProductNotFound);
        }

        List<ProductChannelLinkDto> items = product.ChannelProducts
            .OrderBy(link => link.Channel.Name)
            .ThenBy(link => link.ExternalProductId)
            .Select(link => new ProductChannelLinkDto
            {
                ChannelId = link.ChannelId,
                ChannelName = link.Channel.Name,
                ChannelCode = link.Channel.Code,
                ExternalProductId = link.ExternalProductId,
                ExternalSku = link.ExternalSku,
                Name = link.Name,
                Description = link.Description,
                PackingUnit = ToPackingUnitDto(PackingUnitResolver.ResolveForChannel(product, link.ChannelId)),
                Barcodes = link.Barcodes
                    .OrderBy(barcode => barcode.Value)
                    .Select(barcode => new ChannelProductBarcodeDto
                    {
                        Value = barcode.Value,
                        Type = barcode.Type,
                    })
                    .ToList(),
                Photos = link.Photos
                    .Where(photo => photo.Status == ProductPhotoStatus.Uploaded)
                    .OrderBy(photo => photo.DisplayOrder)
                    .ThenBy(photo => photo.SizeVariant == "thumbnail" ? 0 : 1)
                    .Select(photo => new ProductChannelPhotoDto
                    {
                        DisplayOrder = photo.DisplayOrder,
                        SizeVariant = photo.SizeVariant,
                        Url = _photoService.GetPublicUrl(photo.StorageKey),
                    })
                    .ToList(),
                LastSyncedAt = link.LastSyncedAt,
                IsActive = link.IsActive,
                Status = link.Status,
                ExternalStatus = link.ExternalStatus,
            })
            .ToList();

        return new GetProductChannelLinksResponse { Items = items };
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
