using System.IO;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Storage;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Catalog.Application.Services;

/// <summary>
/// Manual management of the product's own gallery: upload from an operator's file, removal and
/// reordering. Each logical photo is addressed by <see cref="ProductPhoto.GroupId"/>; its size
/// variants are written, removed and renumbered together.
/// </summary>
public class ManualProductPhotoService : IManualProductPhotoService
{
    /// <summary>Maximum number of live photos a product may hold.</summary>
    public const int MaxPhotosPerProduct = 30;

    /// <summary>Maximum accepted upload size in bytes.</summary>
    public const long MaxUploadBytes = 10 * 1024 * 1024;

    /// <summary>Long side of the large variant, in pixels.</summary>
    public const int LargeMaxDimension = 1600;

    /// <summary>Long side of the thumbnail variant, in pixels.</summary>
    public const int ThumbnailMaxDimension = 400;

    private const int WebpQuality = 82;

    private const string WebPContentType = "image/webp";

    private const string CacheControl = "public, max-age=31536000, immutable";

    private readonly IProductRepository _repository;
    private readonly IImageProcessor _imageProcessor;
    private readonly IObjectStorage _objectStorage;
    private readonly ITenantContext _tenantContext;
    private readonly ICatalogTransactionFactory _transactionFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ManualProductPhotoService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ManualProductPhotoService"/> class.
    /// </summary>
    /// <param name="repository">Product repository bound to the scope's persistence context.</param>
    /// <param name="imageProcessor">Image decoder and WebP encoder.</param>
    /// <param name="objectStorage">Blob storage of the product photos area.</param>
    /// <param name="tenantContext">Source of the current tenant; photos are keyed by it.</param>
    /// <param name="transactionFactory">Transaction boundary for multi-row changes.</param>
    /// <param name="timeProvider">Clock source.</param>
    /// <param name="logger">Logger.</param>
    public ManualProductPhotoService(
        IProductRepository repository,
        IImageProcessor imageProcessor,
        IObjectStorage objectStorage,
        ITenantContext tenantContext,
        ICatalogTransactionFactory transactionFactory,
        TimeProvider timeProvider,
        ILogger<ManualProductPhotoService> logger)
    {
        _repository = repository;
        _imageProcessor = imageProcessor;
        _objectStorage = objectStorage;
        _tenantContext = tenantContext;
        _transactionFactory = transactionFactory;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<ProductPhoto> AddAsync(
        Product product,
        string originalFileName,
        Stream content,
        CancellationToken cancellationToken)
    {
        if (content is null)
        {
            throw new ArgumentNullException(nameof(content));
        }

        if (!content.CanSeek)
        {
            throw new ArgumentException("Поток изображения должен поддерживать позиционирование.", nameof(content));
        }

        if (content.Length > MaxUploadBytes)
        {
            throw new AppException(CatalogErrorCodes.ProductPhotoTooLarge);
        }

        Guid tenantId = _tenantContext.TenantId
            ?? throw new InvalidOperationException("Cannot store a manual photo without a resolved TenantId.");

        List<ProductPhoto> livePhotos = product.Photos
            .Where(p => p.Status == ProductPhotoStatus.Uploaded)
            .ToList();

        int liveGroups = livePhotos.Select(p => p.GroupId).Distinct().Count();
        if (liveGroups >= MaxPhotosPerProduct)
        {
            throw new AppException(CatalogErrorCodes.ProductPhotoLimitExceeded);
        }

        ImageProcessingResult variants;

        try
        {
            variants = _imageProcessor.Process(content, LargeMaxDimension, ThumbnailMaxDimension, WebpQuality);
        }
        catch (InvalidImageException)
        {
            throw new AppException(CatalogErrorCodes.ProductPhotoInvalidImage);
        }

        Guid groupId = EntityId.New();
        Guid largeId = EntityId.New();
        Guid thumbnailId = EntityId.New();
        DateTimeOffset now = _timeProvider.GetUtcNow();
        int displayOrder = livePhotos.Count == 0
            ? 1
            : livePhotos.Max(p => p.DisplayOrder) + 1;

        string sanitizedFileName = SanitizeFileName(originalFileName);
        string externalPrefix = "manual:" + groupId.ToString("N");

        List<PreparedPhotoVariant> prepared = new List<PreparedPhotoVariant>
        {
            new PreparedPhotoVariant(ProductPhoto.LargeSizeVariant, largeId, variants.Large, displayOrder, groupId, externalPrefix + ":large"),
            new PreparedPhotoVariant(ProductPhoto.ThumbnailSizeVariant, thumbnailId, variants.Thumbnail, displayOrder, groupId, externalPrefix + ":thumbnail"),
        };

        List<string> uploadedKeys = new List<string>();
        List<ProductPhoto> addedPhotos = new List<ProductPhoto>();

        try
        {
            foreach (PreparedPhotoVariant variant in prepared)
            {
                string key = ProductPhotoKeys.Build(tenantId, product.Id, variant.Image.ContentHash);
                bool alreadyExists = await _objectStorage.ExistsAsync(
                    StorageArea.ProductPhotos,
                    key,
                    cancellationToken);

                await _objectStorage.UploadAsync(
                    StorageArea.ProductPhotos,
                    key,
                    new MemoryStream(variant.Image.Bytes, writable: false),
                    WebPContentType,
                    CacheControl,
                    cancellationToken);

                if (!alreadyExists)
                {
                    uploadedKeys.Add(key);
                }

                ProductPhoto photo = new ProductPhoto
                {
                    Id = variant.Id,
                    ProductId = product.Id,
                    GroupId = groupId,
                    DisplayOrder = displayOrder,
                    SizeVariant = variant.SizeVariant,
                    StorageKey = key,
                    ContentHash = variant.Image.ContentHash,
                    OriginalFileName = sanitizedFileName,
                    ContentType = WebPContentType,
                    SizeBytes = variant.Image.Bytes.Length,
                    Width = variant.Image.Width,
                    Height = variant.Image.Height,
                    Status = ProductPhotoStatus.Uploaded,
                    Source = MarketplacePhotoSources.Manual,
                    ExternalId = variant.ExternalId,
                    LastCheckedAt = now,
                    CreatedAt = now,
                };

                product.Photos.Add(photo);
                addedPhotos.Add(photo);
            }

            await _repository.SaveChangesAsync(cancellationToken);

            return addedPhotos.Single(p => p.SizeVariant == ProductPhoto.LargeSizeVariant);
        }
        catch
        {
            foreach (ProductPhoto photo in addedPhotos)
            {
                product.Photos.Remove(photo);
            }

            if (uploadedKeys.Count > 0)
            {
                try
                {
                    await _objectStorage.DeleteManyAsync(
                        StorageArea.ProductPhotos,
                        uploadedKeys.Distinct().ToList(),
                        CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to clean up uploaded photo blobs for Product {ProductId}", product.Id);
                }
            }

            throw;
        }
    }

    /// <inheritdoc/>
    public async Task RemoveAsync(Product product, Guid groupId, CancellationToken cancellationToken)
    {
        List<ProductPhoto> photos = product.Photos
            .Where(p => p.GroupId == groupId && p.Status == ProductPhotoStatus.Uploaded)
            .ToList();

        if (photos.Count == 0)
        {
            throw new AppException(CatalogErrorCodes.ProductPhotoNotFound);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        foreach (ProductPhoto photo in photos)
        {
            photo.Status = ProductPhotoStatus.Removed;
            photo.RemovedAt = now;
            photo.UpdatedAt = now;
        }

        await _repository.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task ReorderAsync(Product product, IReadOnlyList<Guid> groupIds, CancellationToken cancellationToken)
    {
        List<ProductPhoto> livePhotos = product.Photos
            .Where(p => p.Status == ProductPhotoStatus.Uploaded)
            .ToList();

        List<Guid> liveGroups = livePhotos.Select(p => p.GroupId).Distinct().ToList();
        bool valid = groupIds.Count == liveGroups.Count
            && groupIds.Distinct().Count() == groupIds.Count
            && groupIds.All(liveGroups.Contains);

        if (!valid)
        {
            throw new AppException(CatalogErrorCodes.ProductPhotoInvalidOrder);
        }

        await using ICatalogTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);

        try
        {
            for (int i = 0; i < groupIds.Count; i++)
            {
                foreach (ProductPhoto photo in livePhotos.Where(p => p.GroupId == groupIds[i]))
                {
                    photo.DisplayOrder = -(i + 1);
                }
            }

            await _repository.SaveChangesAsync(cancellationToken);

            for (int i = 0; i < groupIds.Count; i++)
            {
                foreach (ProductPhoto photo in livePhotos.Where(p => p.GroupId == groupIds[i]))
                {
                    photo.DisplayOrder = i + 1;
                }
            }

            await _repository.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private static string SanitizeFileName(string? originalFileName)
    {
        if (string.IsNullOrWhiteSpace(originalFileName))
        {
            return "photo.webp";
        }

        string fileName = Path.GetFileName(originalFileName.Trim());
        if (fileName.Length > 255)
        {
            fileName = fileName[..255];
        }

        return string.IsNullOrWhiteSpace(fileName) ? "photo.webp" : fileName;
    }

    private sealed record PreparedPhotoVariant(
        string SizeVariant,
        Guid Id,
        ProcessedImage Image,
        int DisplayOrder,
        Guid GroupId,
        string ExternalId);
}
