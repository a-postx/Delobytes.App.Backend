using System;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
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
/// The product card is read by several callers that differ only in what they need: the card itself,
/// a yes/no answer, or the deletion lifecycle. Each of them must read what it asked for — the tracked
/// card for commands, an untracked graph for the card page, a single row for the deletion poll — and
/// none of them may drag the whole graph along with it.
/// </summary>
public class ProductRepositoryReadTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    [Fact]
    public async Task GetByIdAsync_KeepsTheGraphTrackedForCommandHandlers()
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
        readContext.ChangeTracker.Entries<Product>().Should().ContainSingle(
            "a command handler changes the product and relies on SaveChanges to persist it");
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

    [Fact]
    public async Task GetReadOnlyByIdAsync_LoadsTheWholeGraphWithoutTrackingIt()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        Guid productId = await SeedProductAsync(databaseName);

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        Product? loaded = await repository.GetReadOnlyByIdAsync(productId, CancellationToken.None);

        // Assert
        loaded.Should().NotBeNull();
        loaded!.Barcodes.Should().HaveCount(2);
        loaded.PackingUnits.Should().ContainSingle();
        loaded.Photos.Should().ContainSingle();

        ChannelProduct link = loaded.ChannelProducts.Should().ContainSingle().Subject;
        link.Channel.Should().NotBeNull("the response maps the channel name and code");
        link.Channel.Name.Should().Be("Wildberries");

        // The card carries the identity of the link only: the channel's own barcodes and photos are
        // read by the channels tab, so they must not be joined into every card open.
        link.Barcodes.Should().BeEmpty();
        link.Photos.Should().BeEmpty();

        readContext.ChangeTracker.Entries().Should().BeEmpty(
            "the card page reads the graph and never writes it back");
    }

    [Fact]
    public async Task GetWithChannelLinkDetailsAsync_LoadsChannelOwnedContentWithoutTheCardGalleries()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        Guid productId = await SeedProductAsync(databaseName);

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        Product? loaded = await repository.GetWithChannelLinkDetailsAsync(productId, CancellationToken.None);

        // Assert
        loaded.Should().NotBeNull();

        ChannelProduct link = loaded!.ChannelProducts.Should().ContainSingle().Subject;
        link.Channel.Should().NotBeNull();
        link.Barcodes.Should().ContainSingle();
        link.Photos.Should().ContainSingle();

        // The tab resolves the link dimensions from the product's packing units, so they are loaded.
        loaded.PackingUnits.Should().ContainSingle();

        // The product's own gallery and canonical barcodes are not shown by the tab and stay out.
        loaded.Barcodes.Should().BeEmpty();
        loaded.Photos.Should().BeEmpty();

        readContext.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task GetReadOnlyByIdAsync_UnknownProduct_ReturnsNull()
    {
        // Arrange
        CatalogDbContext readContext = BuildContext(Guid.NewGuid().ToString());
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        Product? loaded = await repository.GetReadOnlyByIdAsync(Guid.NewGuid(), CancellationToken.None);

        // Assert
        loaded.Should().BeNull();
    }

    [Fact]
    public async Task ExistsAsync_AnswersForBothAKnownAndAnUnknownProduct()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        Guid productId = await SeedProductAsync(databaseName);

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        bool known = await repository.ExistsAsync(productId, CancellationToken.None);
        bool unknown = await repository.ExistsAsync(Guid.NewGuid(), CancellationToken.None);

        // Assert
        known.Should().BeTrue();
        unknown.Should().BeFalse();
        readContext.ChangeTracker.Entries().Should().BeEmpty("an existence check loads no entity");
    }

    [Fact]
    public async Task GetDeletionStateAsync_ReturnsTheLifecycleColumnsOfAPendingDeletion()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        DateTimeOffset requestedAt = new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
        Guid productId = await SeedProductAsync(databaseName, product => product.TryRequestDeletion(requestedAt));

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        ProductDeletionState? state = await repository.GetDeletionStateAsync(productId, CancellationToken.None);

        // Assert
        state.Should().NotBeNull();
        state!.ProductId.Should().Be(productId);
        state.Status.Should().Be(ProductStatus.DeletionPending);
        state.DeletionRequestedAt.Should().Be(requestedAt);
        state.DeletedAt.Should().BeNull();
        readContext.ChangeTracker.Entries().Should().BeEmpty(
            "the deletion poll projects three columns and materialises no card graph");
    }

    [Fact]
    public async Task GetDeletionStateAsync_UnknownProduct_ReturnsNull()
    {
        // Arrange
        CatalogDbContext readContext = BuildContext(Guid.NewGuid().ToString());
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        ProductDeletionState? state = await repository.GetDeletionStateAsync(Guid.NewGuid(), CancellationToken.None);

        // Assert
        state.Should().BeNull();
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
            Type = "EAN13",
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
            Type = "EAN13",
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
