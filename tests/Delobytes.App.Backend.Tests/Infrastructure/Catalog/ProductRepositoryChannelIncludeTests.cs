using System;
using System.Collections.Generic;
using System.Linq;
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
/// ProductRepository must eagerly load ChannelProducts.Channel through a single fixed
/// Include chain (no per-call Select projections that would hide an N+1), so query handlers
/// can read cp.Channel.Name/Code without a second round-trip per product.
/// </summary>
public class ProductRepositoryChannelIncludeTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    [Fact]
    public async Task GetByIdAsync_LoadsChannelProductsWithChannelNavigation()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        Channel channel = new Channel
        {
            Id = Guid.NewGuid(),
            Name = "Wildberries",
            Code = "wildberries",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        Product product = new Product
        {
            Id = Guid.NewGuid(),
            Code = "P-000001",
            Sku = "SKU-001",
            Name = "Test product",
            CreatedAt = DateTimeOffset.UtcNow,
        };

        product.ChannelProducts.Add(new ChannelProduct
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            ChannelId = channel.Id,
            ExternalProductId = "123456789",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        setupContext.Channels.Add(channel);
        setupContext.Products.Add(product);
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        Product? loaded = await repository.GetByIdAsync(product.Id, CancellationToken.None);

        // Assert
        loaded.Should().NotBeNull();
        loaded!.ChannelProducts.Should().ContainSingle();
        ChannelProduct loadedLink = loaded.ChannelProducts.First();
        loadedLink.Channel.Should().NotBeNull("the handler maps cp.Channel.Name/Code and must not hit a lazy-load exception");
        loadedLink.Channel.Name.Should().Be("Wildberries");
        loadedLink.Channel.Code.Should().Be("wildberries");
    }

    [Fact]
    public async Task GetListPageAsync_LoadsChannelLinkIdentityWithoutMaterialisingTheProductGraph()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        Channel wbChannel = new Channel { Id = Guid.NewGuid(), Name = "Wildberries", Code = "wildberries", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        Channel ozonChannel = new Channel { Id = Guid.NewGuid(), Name = "Ozon", Code = "ozon", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };

        Product linkedProduct = BuildProduct("P-000001", "SKU-001", "Linked product");
        linkedProduct.ChannelProducts.Add(new ChannelProduct
        {
            Id = Guid.NewGuid(),
            ProductId = linkedProduct.Id,
            ChannelId = wbChannel.Id,
            ExternalProductId = "111",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        Product manualProduct = BuildProduct("P-000002", "SKU-002", "Manual product");

        setupContext.Channels.AddRange(wbChannel, ozonChannel);
        setupContext.Products.AddRange(linkedProduct, manualProduct);
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        (int totalCount, IReadOnlyList<ProductListRow> rows) = await repository.GetListPageAsync(
            null, null, null, null, false, CancellationToken.None);

        // Assert
        totalCount.Should().Be(2);
        rows.Should().HaveCount(2);

        ProductListRow linkedRow = rows.Single(row => row.Id == linkedProduct.Id);
        ProductListChannelLinkRow link = linkedRow.ChannelLinks.Should().ContainSingle().Subject;
        link.ChannelId.Should().Be(wbChannel.Id);
        link.ChannelName.Should().Be("Wildberries");
        link.ChannelCode.Should().Be("wildberries");
        link.ExternalProductId.Should().Be("111");

        ProductListRow manualRow = rows.Single(row => row.Id == manualProduct.Id);
        manualRow.ChannelLinks.Should().BeEmpty();

        readContext.ChangeTracker.Entries().Should().BeEmpty(
            "the list is projected and nothing in it is written back");
    }

    [Fact]
    public async Task GetListPageAsync_ReadsOnlyTheThumbnailVariantAndSkipsCanonicalBarcodes()
    {
        // Arrange: the list renders one thumbnail; the large variant and the barcodes are not read.
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        Product product = BuildProduct("P-000001", "SKU-001", "Product with photos");

        product.Barcodes.Add(new ProductBarcode
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Value = "4600000000001",
            Type = "EAN13",
            IsDefault = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        product.Photos.Add(BuildPhoto(product.Id, "large", "product-photos/large.webp"));
        product.Photos.Add(BuildPhoto(product.Id, ProductPhoto.ThumbnailSizeVariant, "product-photos/thumb.webp"));

        setupContext.Products.Add(product);
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        ProductRepository repository = new ProductRepository(readContext);

        // Act
        (int _, IReadOnlyList<ProductListRow> rows) = await repository.GetListPageAsync(
            null, null, null, null, false, CancellationToken.None);

        // Assert
        ProductListRow row = rows.Should().ContainSingle().Subject;
        row.Thumbnail.Should().NotBeNull();
        row.Thumbnail!.SizeVariant.Should().Be(ProductPhoto.ThumbnailSizeVariant);
        row.Thumbnail.StorageKey.Should().Be("product-photos/thumb.webp");

        readContext.ChangeTracker.Entries().Should().BeEmpty();
    }

    private static Product BuildProduct(string code, string sku, string name)
    {
        return new Product
        {
            Id = Guid.NewGuid(),
            Code = code,
            Sku = sku,
            Name = name,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static ProductPhoto BuildPhoto(Guid productId, string sizeVariant, string storageKey)
    {
        return new ProductPhoto
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            DisplayOrder = 1,
            SizeVariant = sizeVariant,
            StorageKey = storageKey,
            OriginalFileName = "photo.webp",
            ContentType = "image/webp",
            SizeBytes = 128,
            Source = "Wildberries",
            ExternalId = "1_" + sizeVariant,
            Status = ProductPhotoStatus.Uploaded,
            CreatedAt = DateTimeOffset.UtcNow,
        };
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
