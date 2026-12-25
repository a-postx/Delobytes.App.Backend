using System;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Contracts.Interfaces;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Infrastructure.Catalog;

/// <summary>
/// The tracked write-side loaders of <see cref="ProductRepository"/>: each command loads only the
/// collections it changes and never pulls the rest of the card graph with it. Read-side scenarios
/// live in <see cref="ProductReadStoreTests"/>.
/// </summary>
public class ProductRepositoryReadTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    [Fact]
    public async Task GetByIdAsync_LoadsOnlyTheProductTracked()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        Guid productId = await SeedProductAsync(databaseName);

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        Product? loaded = await repository.GetByIdAsync(productId, CancellationToken.None);

        // Assert
        loaded.Should().NotBeNull();
        loaded!.Barcodes.Should().BeEmpty("lifecycle transitions never read the barcodes");
        loaded.PackingUnits.Should().BeEmpty("lifecycle transitions never read the packing units");
        loaded.Photos.Should().BeEmpty("lifecycle transitions never read the photos");
        loaded.ChannelProducts.Should().BeEmpty("lifecycle transitions never read the channel links");
        readContext.ChangeTracker.Entries<Product>().Should().ContainSingle(
            "a command handler changes the product and relies on SaveChanges to persist it");
    }

    [Fact]
    public async Task GetWithBarcodesAndPackingUnitsByIdAsync_LoadsTheCollectionsTheUpdateReplaces()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        Guid productId = await SeedProductAsync(databaseName);

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        Product? loaded = await repository.GetWithBarcodesAndPackingUnitsByIdAsync(
            productId, CancellationToken.None);

        // Assert
        loaded.Should().NotBeNull();
        loaded!.Barcodes.Should().HaveCount(2);
        loaded.PackingUnits.Should().ContainSingle();
        loaded.Photos.Should().BeEmpty("the update command never touches the gallery");
        loaded.ChannelProducts.Should().BeEmpty("the update command never touches the channel links");
        readContext.ChangeTracker.Entries<Product>().Should().ContainSingle(
            "the update command changes the product and relies on SaveChanges to persist it");
    }

    [Fact]
    public async Task GetWithChannelProductsByIdAsync_LoadsOnlyChannelLinksTracked()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        Guid productId = await SeedProductAsync(databaseName);

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        Product? loaded = await repository.GetWithChannelProductsByIdAsync(productId, CancellationToken.None);

        // Assert
        loaded.Should().NotBeNull();
        loaded!.ChannelProducts.Should().ContainSingle();
        loaded.Photos.Should().BeEmpty("a deletion request does not read the photo gallery");
        loaded.Barcodes.Should().BeEmpty("a deletion request does not read the barcodes");
        loaded.PackingUnits.Should().BeEmpty("a deletion request does not read the packing units");
        readContext.ChangeTracker.Entries<Product>().Should().ContainSingle(
            "a deletion request changes the product and relies on SaveChanges to persist it");
    }

    [Fact]
    public async Task GetWithPhotosByIdAsync_LoadsOnlyPhotosTracked()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        Guid productId = await SeedProductAsync(databaseName);

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        Product? loaded = await repository.GetWithPhotosByIdAsync(productId, CancellationToken.None);

        // Assert
        loaded.Should().NotBeNull();
        loaded!.Photos.Should().ContainSingle();
        loaded.Barcodes.Should().BeEmpty("photo commands never read the barcodes");
        loaded.PackingUnits.Should().BeEmpty("photo commands never read the packing units");
        loaded.ChannelProducts.Should().BeEmpty("photo commands never read the channel links");
        readContext.ChangeTracker.Entries<Product>().Should().ContainSingle(
            "photo commands mutate the tracked product and rely on SaveChanges");
    }

    private async Task<Guid> SeedProductAsync(string databaseName, Action<Product>? configure = null)
    {
        CatalogDbContext setupContext = BuildContext(databaseName);

        Channel channel = BuildChannel();
        Product product = BuildProduct(channel.Id);

        configure?.Invoke(product);

        setupContext.Channels.Add(channel);
        setupContext.Products.Add(product);
        await setupContext.SaveChangesAsync();

        return product.Id;
    }

    private static Channel BuildChannel()
    {
        return new Channel
        {
            Id = Guid.NewGuid(),
            Name = "Wildberries",
            Code = "wildberries",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static Product BuildProduct(Guid channelId)
    {
        Product product = new Product
        {
            Id = Guid.NewGuid(),
            Code = "P-000001",
            Sku = "SKU-001",
            Name = "Test product",
            CreatedAt = DateTimeOffset.UtcNow,
        };

        product.Barcodes.Add(BuildBarcode(product.Id, "4600000000001", isDefault: true));
        product.Barcodes.Add(BuildBarcode(product.Id, "4600000000002", isDefault: false));
        product.PackingUnits.Add(BuildPackingUnit(product.Id));
        product.Photos.Add(BuildPhoto(product.Id));
        product.ChannelProducts.Add(BuildChannelLink(product.Id, channelId));

        return product;
    }

    private static ProductBarcode BuildBarcode(Guid productId, string value, bool isDefault)
    {
        return new ProductBarcode
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            Value = value,
            IsDefault = isDefault,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static PackingUnit BuildPackingUnit(Guid productId)
    {
        return new PackingUnit
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            LengthCm = 20m,
            WidthCm = 10m,
            HeightCm = 5m,
            WeightKg = 0.4m,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static ProductPhoto BuildPhoto(Guid productId)
    {
        return new ProductPhoto
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            DisplayOrder = 1,
            SizeVariant = "thumbnail",
            StorageKey = "product-photos/" + productId.ToString("N") + "/thumb.webp",
            OriginalFileName = "photo.webp",
            ContentType = "image/webp",
            SizeBytes = 128,
            Source = "Wildberries",
            ExternalId = "1_thumbnail",
            Status = ProductPhotoStatus.Uploaded,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static ChannelProduct BuildChannelLink(Guid productId, Guid channelId)
    {
        ChannelProduct link = new ChannelProduct
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            ChannelId = channelId,
            ExternalProductId = "123456789",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        link.Barcodes.Add(new ChannelProductBarcode
        {
            Id = Guid.NewGuid(),
            ChannelProductId = link.Id,
            Value = "4600000000001",
            CreatedAt = DateTimeOffset.UtcNow,
        });

        link.Photos.Add(new ChannelProductPhoto
        {
            Id = Guid.NewGuid(),
            ChannelProductId = link.Id,
            ExternalId = "1_thumbnail",
            DisplayOrder = 1,
            SizeVariant = "thumbnail",
            StorageKey = "channel-photos/" + link.Id.ToString("N") + "/thumb.webp",
            ContentType = "image/webp",
            SizeBytes = 128,
            Source = "Wildberries",
            Status = ProductPhotoStatus.Uploaded,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        return link;
    }

    private CatalogDbContext BuildContext(string databaseName)
    {
        DbContextOptions<CatalogDbContext> options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        Mock<ITenantContext> tenantContextMock = new Mock<ITenantContext>();
        tenantContextMock.Setup(t => t.TenantId).Returns(_tenantId);

        return new CatalogDbContext(options, tenantContextMock.Object);
    }
}
