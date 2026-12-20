using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Imaging;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Storage;
using Delobytes.Testing.Numbering;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using SkiaSharp;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog;

/// <summary>
/// Tests for the manual product gallery: upload, removal and reordering, with the real SkiaSharp
/// image pipeline behind a fake repository and storage.
/// </summary>
public class ManualProductPhotoServiceTests
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    // ---------- Upload ----------

    [Fact]
    public async Task AddAsync_ValidImage_CreatesLargeAndThumbnailInOneGroup()
    {
        Product product = BuildProduct();
        ServiceFixture fixture = BuildFixture();
        fixture.Repository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        byte[] png = CreateImage(800, 600, SKEncodedImageFormat.Png);

        ProductPhoto large = await fixture.Service.AddAsync(product, "photo.png", ToStream(png), CancellationToken.None);

        large.SizeVariant.Should().Be(ProductPhoto.LargeSizeVariant);
        large.Source.Should().Be(MarketplacePhotoSources.Manual);
        large.Status.Should().Be(ProductPhotoStatus.Uploaded);
        large.OriginalFileName.Should().Be("photo.png");
        large.ContentType.Should().Be("image/webp");
        large.GroupId.Should().NotBeEmpty();

        product.Photos.Should().HaveCount(2);
        product.Photos.Should().OnlyContain(p => p.GroupId == large.GroupId);
        product.Photos.Select(p => p.SizeVariant).Should().BeEquivalentTo(
            new[] { ProductPhoto.LargeSizeVariant, ProductPhoto.ThumbnailSizeVariant });
        product.Photos.Should().OnlyContain(p => p.DisplayOrder == 1);
        product.Photos.Should().OnlyContain(p => p.ExternalId.StartsWith($"manual:{large.GroupId:N}", StringComparison.Ordinal));

        fixture.Storage.Verify(
            s => s.UploadAsync(
                StorageArea.ProductPhotos,
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                "image/webp",
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task AddAsync_ValidImage_ScalesVariantsToRequestedBounds()
    {
        Product product = BuildProduct();
        ServiceFixture fixture = BuildFixture();
        fixture.Repository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        byte[] png = CreateImage(3200, 1600, SKEncodedImageFormat.Png);

        ProductPhoto large = await fixture.Service.AddAsync(product, "big.png", ToStream(png), CancellationToken.None);

        ProductPhoto thumbnail = product.Photos.Single(p => p.SizeVariant == ProductPhoto.ThumbnailSizeVariant);

        large.Width.Should().Be(ManualProductPhotoService.LargeMaxDimension);
        large.Height.Should().Be(ManualProductPhotoService.LargeMaxDimension / 2);
        thumbnail.Width.Should().Be(ManualProductPhotoService.ThumbnailMaxDimension);
        thumbnail.Height.Should().Be(ManualProductPhotoService.ThumbnailMaxDimension / 2);
    }

    [Fact]
    public async Task AddAsync_UsesContentAddressedKeysForBothVariants()
    {
        Product product = BuildProduct();
        ServiceFixture fixture = BuildFixture();
        fixture.Repository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        byte[] png = CreateImage(800, 600, SKEncodedImageFormat.Jpeg);

        ProductPhoto large = await fixture.Service.AddAsync(product, "photo.jpg", ToStream(png), CancellationToken.None);
        ProductPhoto thumbnail = product.Photos.Single(p => p.SizeVariant == ProductPhoto.ThumbnailSizeVariant);

        large.StorageKey.Should().EndWith(large.ContentHash + ".webp");
        thumbnail.StorageKey.Should().EndWith(thumbnail.ContentHash + ".webp");
        large.StorageKey.Should().NotBe(thumbnail.StorageKey);
    }

    [Fact]
    public async Task AddAsync_NextPhoto_GetsNextDisplayOrder()
    {
        Product product = BuildProduct();
        product.Photos.Add(BuildPhoto(1, "group-1", ProductPhoto.LargeSizeVariant));
        product.Photos.Add(BuildPhoto(1, "group-1", ProductPhoto.ThumbnailSizeVariant));
        ServiceFixture fixture = BuildFixture();
        fixture.Repository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        ProductPhoto added = await fixture.Service.AddAsync(
            product,
            "second.png",
            ToStream(CreateImage(640, 480, SKEncodedImageFormat.Png)),
            CancellationToken.None);

        added.DisplayOrder.Should().Be(2);
    }

    [Fact]
    public async Task AddAsync_AtLimit_RejectsWithLimitExceeded()
    {
        Product product = BuildProduct();
        for (int i = 1; i <= ManualProductPhotoService.MaxPhotosPerProduct; i++)
        {
            product.Photos.Add(BuildPhoto(i, "group-" + i, ProductPhoto.LargeSizeVariant));
            product.Photos.Add(BuildPhoto(i, "group-" + i, ProductPhoto.ThumbnailSizeVariant));
        }

        ServiceFixture fixture = BuildFixture();

        Func<Task> act = () => fixture.Service.AddAsync(
            product,
            "extra.png",
            ToStream(CreateImage(640, 480, SKEncodedImageFormat.Png)),
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(Delobytes.App.Backend.Catalog.Contracts.Errors.CatalogErrorCodes.ProductPhotoLimitExceeded);
    }

    [Fact]
    public async Task AddAsync_RemovedPhotosDoNotCountTowardsLimit()
    {
        Product product = BuildProduct();
        for (int i = 1; i <= ManualProductPhotoService.MaxPhotosPerProduct; i++)
        {
            ProductPhoto large = BuildPhoto(i, "group-" + i, ProductPhoto.LargeSizeVariant);
            large.Status = ProductPhotoStatus.Removed;
            ProductPhoto thumbnail = BuildPhoto(i, "group-" + i, ProductPhoto.ThumbnailSizeVariant);
            thumbnail.Status = ProductPhotoStatus.Removed;
            product.Photos.Add(large);
            product.Photos.Add(thumbnail);
        }

        ServiceFixture fixture = BuildFixture();
        fixture.Repository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        ProductPhoto added = await fixture.Service.AddAsync(
            product,
            "photo.png",
            ToStream(CreateImage(640, 480, SKEncodedImageFormat.Png)),
            CancellationToken.None);

        added.Status.Should().Be(ProductPhotoStatus.Uploaded);
    }

    [Fact]
    public async Task AddAsync_TooLarge_RejectsBeforeDecoding()
    {
        Product product = BuildProduct();
        ServiceFixture fixture = BuildFixture();
        byte[] oversized = new byte[ManualProductPhotoService.MaxUploadBytes + 1];

        Func<Task> act = () => fixture.Service.AddAsync(product, "huge.png", ToStream(oversized), CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(Delobytes.App.Backend.Catalog.Contracts.Errors.CatalogErrorCodes.ProductPhotoTooLarge);
        product.Photos.Should().BeEmpty();
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3, 4 })]
    [InlineData(new byte[0])]
    public async Task AddAsync_InvalidBytes_RejectsWithInvalidImage(byte[] content)
    {
        Product product = BuildProduct();
        ServiceFixture fixture = BuildFixture();

        Func<Task> act = () => fixture.Service.AddAsync(product, "broken.png", ToStream(content), CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(Delobytes.App.Backend.Catalog.Contracts.Errors.CatalogErrorCodes.ProductPhotoInvalidImage);
    }

    [Fact]
    public async Task AddAsync_UnsupportedFormat_RejectsWithInvalidImage()
    {
        Product product = BuildProduct();
        ServiceFixture fixture = BuildFixture();
        byte[] gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==");

        Func<Task> act = () => fixture.Service.AddAsync(product, "anim.gif", ToStream(gif), CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(Delobytes.App.Backend.Catalog.Contracts.Errors.CatalogErrorCodes.ProductPhotoInvalidImage);
        product.Photos.Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_SaveFails_CleansUpBlobsAndRows()
    {
        Product product = BuildProduct();
        ServiceFixture fixture = BuildFixture();
        fixture.Repository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        Func<Task> act = () => fixture.Service.AddAsync(
            product,
            "photo.png",
            ToStream(CreateImage(640, 480, SKEncodedImageFormat.Png)),
            CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();

        product.Photos.Should().BeEmpty();
        fixture.Storage.Verify(
            s => s.DeleteManyAsync(
                StorageArea.ProductPhotos,
                It.Is<IReadOnlyCollection<string>>(keys => keys.Count == 2),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task AddAsync_SaveFails_DoesNotDeleteBlobsThatAlreadyExisted()
    {
        Product product = BuildProduct();
        ServiceFixture fixture = BuildFixture();
        fixture.Repository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));
        fixture.Storage
            .Setup(s => s.ExistsAsync(StorageArea.ProductPhotos, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        Func<Task> act = () => fixture.Service.AddAsync(
            product,
            "duplicate.png",
            ToStream(CreateImage(640, 480, SKEncodedImageFormat.Png)),
            CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();

        fixture.Storage.Verify(
            s => s.DeleteManyAsync(
                It.IsAny<StorageArea>(),
                It.IsAny<IReadOnlyCollection<string>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task AddAsync_SanitizesFileName()
    {
        Product product = BuildProduct();
        ServiceFixture fixture = BuildFixture();
        fixture.Repository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        ProductPhoto added = await fixture.Service.AddAsync(
            product,
            "../../etc/passwd.png",
            ToStream(CreateImage(640, 480, SKEncodedImageFormat.Png)),
            CancellationToken.None);

        added.OriginalFileName.Should().Be("passwd.png");
    }

    // ---------- Removal ----------

    [Fact]
    public async Task RemoveAsync_LiveGroup_MarksBothVariantsRemoved()
    {
        Product product = BuildProduct();
        ProductPhoto large = BuildPhoto(1, "group-1", ProductPhoto.LargeSizeVariant);
        ProductPhoto thumbnail = BuildPhoto(1, "group-1", ProductPhoto.ThumbnailSizeVariant);
        product.Photos.Add(large);
        product.Photos.Add(thumbnail);
        ServiceFixture fixture = BuildFixture();
        fixture.Repository.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        await fixture.Service.RemoveAsync(product, large.GroupId, CancellationToken.None);

        product.Photos.Should().HaveCount(2);
        product.Photos.Should().OnlyContain(p => p.Status == ProductPhotoStatus.Removed);
        product.Photos.Should().OnlyContain(p => p.RemovedAt != null);
        repositorySaveCount(fixture).Should().Be(1);
    }

    [Fact]
    public async Task RemoveAsync_UnknownGroup_RejectsWithNotFound()
    {
        Product product = BuildProduct();
        product.Photos.Add(BuildPhoto(1, "group-1", ProductPhoto.LargeSizeVariant));
        ServiceFixture fixture = BuildFixture();

        Func<Task> act = () => fixture.Service.RemoveAsync(product, Guid.NewGuid(), CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(Delobytes.App.Backend.Catalog.Contracts.Errors.CatalogErrorCodes.ProductPhotoNotFound);
    }

    [Fact]
    public async Task RemoveAsync_AlreadyRemovedGroup_RejectsWithNotFound()
    {
        Product product = BuildProduct();
        ProductPhoto large = BuildPhoto(1, "group-1", ProductPhoto.LargeSizeVariant);
        large.Status = ProductPhotoStatus.Removed;
        product.Photos.Add(large);
        ServiceFixture fixture = BuildFixture();

        Func<Task> act = () => fixture.Service.RemoveAsync(product, large.GroupId, CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(Delobytes.App.Backend.Catalog.Contracts.Errors.CatalogErrorCodes.ProductPhotoNotFound);
    }

    // ---------- Reorder ----------

    [Fact]
    public async Task ReorderAsync_ValidOrder_RenumbersAndCommitsInsideTransaction()
    {
        Product product = BuildProduct();
        ProductPhoto firstLarge = BuildPhoto(1, "group-1", ProductPhoto.LargeSizeVariant);
        ProductPhoto firstThumb = BuildPhoto(1, "group-1", ProductPhoto.ThumbnailSizeVariant);
        ProductPhoto secondLarge = BuildPhoto(2, "group-2", ProductPhoto.LargeSizeVariant);
        ProductPhoto secondThumb = BuildPhoto(2, "group-2", ProductPhoto.ThumbnailSizeVariant);
        product.Photos.Add(firstLarge);
        product.Photos.Add(firstThumb);
        product.Photos.Add(secondLarge);
        product.Photos.Add(secondThumb);

        ServiceFixture fixture = BuildFixture();
        List<int> savedOrders = new List<int>();
        fixture.Repository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback<CancellationToken>(_ => savedOrders.AddRange(product.Photos.Select(p => p.DisplayOrder)))
            .ReturnsAsync(1);

        await fixture.Service.ReorderAsync(
            product,
            new[] { secondLarge.GroupId, firstLarge.GroupId },
            CancellationToken.None);

        firstLarge.DisplayOrder.Should().Be(2);
        firstThumb.DisplayOrder.Should().Be(2);
        secondLarge.DisplayOrder.Should().Be(1);
        secondThumb.DisplayOrder.Should().Be(1);

        savedOrders.Should().HaveCount(8, "two save passes, four rows each");
        savedOrders.Take(4).Should().OnlyContain(order => order <= 0, "the first pass moves rows away from live positions");
        savedOrders.Skip(4).Should().BeEquivalentTo(new[] { 1, 1, 2, 2 });
        fixture.Transactions.CallLog.Should().ContainInOrder("begin", "commit");
        fixture.Transactions.CallLog.Should().NotContain("rollback");
    }

    [Fact]
    public async Task ReorderAsync_MissingGroup_RejectsWithInvalidOrder()
    {
        Product product = BuildProduct();
        ProductPhoto first = BuildPhoto(1, "group-1", ProductPhoto.LargeSizeVariant);
        ProductPhoto second = BuildPhoto(2, "group-2", ProductPhoto.LargeSizeVariant);
        product.Photos.Add(first);
        product.Photos.Add(second);
        ServiceFixture fixture = BuildFixture();

        Func<Task> act = () => fixture.Service.ReorderAsync(product, new[] { first.GroupId }, CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(Delobytes.App.Backend.Catalog.Contracts.Errors.CatalogErrorCodes.ProductPhotoInvalidOrder);
    }

    [Fact]
    public async Task ReorderAsync_UnknownGroup_RejectsWithInvalidOrder()
    {
        Product product = BuildProduct();
        ProductPhoto first = BuildPhoto(1, "group-1", ProductPhoto.LargeSizeVariant);
        product.Photos.Add(first);
        ServiceFixture fixture = BuildFixture();

        Func<Task> act = () => fixture.Service.ReorderAsync(product, new[] { first.GroupId, Guid.NewGuid() }, CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(Delobytes.App.Backend.Catalog.Contracts.Errors.CatalogErrorCodes.ProductPhotoInvalidOrder);
    }

    [Fact]
    public async Task ReorderAsync_DuplicateGroup_RejectsWithInvalidOrder()
    {
        Product product = BuildProduct();
        ProductPhoto first = BuildPhoto(1, "group-1", ProductPhoto.LargeSizeVariant);
        ProductPhoto second = BuildPhoto(2, "group-2", ProductPhoto.LargeSizeVariant);
        product.Photos.Add(first);
        product.Photos.Add(second);
        ServiceFixture fixture = BuildFixture();

        Func<Task> act = () => fixture.Service.ReorderAsync(
            product,
            new[] { first.GroupId, first.GroupId },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(Delobytes.App.Backend.Catalog.Contracts.Errors.CatalogErrorCodes.ProductPhotoInvalidOrder);
    }

    [Fact]
    public async Task ReorderAsync_SaveFails_RollsBackAndPropagates()
    {
        Product product = BuildProduct();
        ProductPhoto first = BuildPhoto(1, "group-1", ProductPhoto.LargeSizeVariant);
        ProductPhoto second = BuildPhoto(2, "group-2", ProductPhoto.LargeSizeVariant);
        product.Photos.Add(first);
        product.Photos.Add(second);
        ServiceFixture fixture = BuildFixture();
        fixture.Repository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        Func<Task> act = () => fixture.Service.ReorderAsync(
            product,
            new[] { second.GroupId, first.GroupId },
            CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        fixture.Transactions.CallLog.Should().ContainInOrder("begin", "rollback");
        fixture.Transactions.CallLog.Should().NotContain("commit");
    }

    private static MemoryStream ToStream(byte[] content)
    {
        return new MemoryStream(content, writable: false);
    }

    private static int repositorySaveCount(ServiceFixture fixture)
    {
        fixture.Repository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        return 1;
    }

    private static Product BuildProduct()
    {
        return new Product
        {
            Id = Guid.NewGuid(),
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            Name = "Товар",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static ProductPhoto BuildPhoto(int displayOrder, string groupId, string sizeVariant)
    {
        return new ProductPhoto
        {
            Id = Guid.NewGuid(),
            GroupId = StableGroupId(groupId),
            DisplayOrder = displayOrder,
            SizeVariant = sizeVariant,
            StorageKey = "product-photos/test/" + Guid.NewGuid().ToString("N") + ".webp",
            ContentHash = new string('a', 64),
            OriginalFileName = "photo.webp",
            ContentType = "image/webp",
            SizeBytes = 64,
            Source = MarketplacePhotoSources.Manual,
            ExternalId = "manual:" + groupId + ":" + sizeVariant,
            Status = ProductPhotoStatus.Uploaded,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static Guid StableGroupId(string groupId)
    {
        byte[] bytes = MD5.HashData(System.Text.Encoding.UTF8.GetBytes(groupId));
        return new Guid(bytes);
    }

    private static byte[] CreateImage(int width, int height, SKEncodedImageFormat format)
    {
        using SKBitmap bitmap = new SKBitmap(width, height);
        using SKCanvas canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(0x33, 0x66, 0x99));

        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(format, 90);

        return data.ToArray();
    }

    private sealed class ServiceFixture
    {
        public Mock<IProductRepository> Repository { get; init; } = new Mock<IProductRepository>();

        public Mock<IObjectStorage> Storage { get; init; } = new Mock<IObjectStorage>();

        public FakeCatalogTransactionFactory Transactions { get; init; } = new FakeCatalogTransactionFactory();

        public ManualProductPhotoService Service { get; init; } = default!;
    }

    private static ServiceFixture BuildFixture()
    {
        Mock<IObjectStorage> storage = new Mock<IObjectStorage>();
        storage
            .Setup(s => s.ExistsAsync(
                It.IsAny<StorageArea>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        storage
            .Setup(s => s.UploadAsync(
                It.IsAny<StorageArea>(),
                It.IsAny<string>(),
                It.IsAny<Stream>(),
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        storage
            .Setup(s => s.DeleteManyAsync(
                It.IsAny<StorageArea>(),
                It.IsAny<IReadOnlyCollection<string>>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        Mock<ITenantContext> tenantContext = new Mock<ITenantContext>();
        tenantContext.Setup(t => t.TenantId).Returns(TenantId);

        SkiaProductImageProcessor imageProcessor = new SkiaProductImageProcessor(new ProductImageProcessingOptions());

        Mock<IProductRepository> repository = new Mock<IProductRepository>();
        FakeCatalogTransactionFactory transactions = new FakeCatalogTransactionFactory();

        return new ServiceFixture
        {
            Repository = repository,
            Storage = storage,
            Transactions = transactions,
            Service = new ManualProductPhotoService(
                repository.Object,
                imageProcessor,
                storage.Object,
                tenantContext.Object,
                transactions,
                TimeProvider.System,
                Mock.Of<ILogger<ManualProductPhotoService>>()),
        };
    }
}
