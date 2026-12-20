using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Commands.ProductPhotos;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Products;
using Delobytes.App.Backend.Catalog.Contracts.Errors;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Commands;

/// <summary>
/// Tests for the photo commands exposed by the product card: mapping of the request, not-found
/// handling and the response built from the canonical gallery.
/// </summary>
public class ProductPhotoCommandHandlerTests
{
    // ---------- Upload ----------

    [Fact]
    public async Task Upload_ProductMissing_ThrowsNotFound()
    {
        Mock<IProductRepository> repository = new Mock<IProductRepository>();
        repository.Setup(r => r.GetWithPhotosByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Product?)null);
        Mock<IManualProductPhotoService> photoService = new Mock<IManualProductPhotoService>();
        UploadProductPhotoCommandHandler handler = BuildUploadHandler(repository, photoService);

        Func<Task> act = () => handler.Handle(
            new UploadProductPhotoCommand
            {
                ProductId = Guid.NewGuid(),
                FileName = "photo.png",
                Content = new MemoryStream(new byte[] { 1 }),
            },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
        photoService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Upload_DeletedProduct_ThrowsNotFound()
    {
        Product product = BuildProduct(ProductStatus.Deleted);
        Mock<IProductRepository> repository = BuildRepository(product);
        Mock<IManualProductPhotoService> photoService = new Mock<IManualProductPhotoService>();
        UploadProductPhotoCommandHandler handler = BuildUploadHandler(repository, photoService);

        Func<Task> act = () => handler.Handle(
            new UploadProductPhotoCommand
            {
                ProductId = product.Id,
                FileName = "photo.png",
                Content = new MemoryStream(new byte[] { 1 }),
            },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
    }

    [Fact]
    public async Task Upload_Success_DelegatesAndReturnsMappedGallery()
    {
        Product product = BuildProduct(ProductStatus.Active);
        Guid groupId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Mock<IProductRepository> repository = BuildRepository(product);
        Mock<IManualProductPhotoService> photoService = new Mock<IManualProductPhotoService>();
        photoService
            .Setup(s => s.AddAsync(product, "photo.png", It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Callback<Product, string, Stream, CancellationToken>((owner, _, _, _) =>
            {
                owner.Photos.Add(BuildPhoto(groupId, 1, ProductPhoto.LargeSizeVariant, now));
                owner.Photos.Add(BuildPhoto(groupId, 1, ProductPhoto.ThumbnailSizeVariant, now));
            })
            .ReturnsAsync(() => product.Photos.First());
        UploadProductPhotoCommandHandler handler = BuildUploadHandler(repository, photoService);

        Stream content = new MemoryStream(new byte[] { 9, 8, 7 });
        ProductPhotosResponse response = await handler.Handle(
            new UploadProductPhotoCommand
            {
                ProductId = product.Id,
                FileName = "photo.png",
                Content = content,
            },
            CancellationToken.None);

        photoService.Verify(
            s => s.AddAsync(product, "photo.png", content, It.IsAny<CancellationToken>()),
            Times.Once);
        response.Photos.Should().HaveCount(2);
        response.Photos.Should().OnlyContain(p => p.GroupId == groupId);
        response.Photos.Should().OnlyContain(p => p.Url.StartsWith("https://cdn.test/", StringComparison.Ordinal));
    }

    // ---------- Delete ----------

    [Fact]
    public async Task Delete_ProductMissing_ThrowsNotFound()
    {
        Mock<IProductRepository> repository = new Mock<IProductRepository>();
        repository.Setup(r => r.GetWithPhotosByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Product?)null);
        Mock<IManualProductPhotoService> photoService = new Mock<IManualProductPhotoService>();
        DeleteProductPhotoCommandHandler handler = BuildDeleteHandler(repository, photoService);

        Func<Task> act = () => handler.Handle(
            new DeleteProductPhotoCommand { ProductId = Guid.NewGuid(), GroupId = Guid.NewGuid() },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
    }

    [Fact]
    public async Task Delete_Success_DelegatesAndReturnsRemainingGallery()
    {
        Product product = BuildProduct(ProductStatus.Active);
        Guid groupId = Guid.NewGuid();
        product.Photos.Add(BuildPhoto(groupId, 1, ProductPhoto.LargeSizeVariant, DateTimeOffset.UtcNow));
        Mock<IProductRepository> repository = BuildRepository(product);
        Mock<IManualProductPhotoService> photoService = new Mock<IManualProductPhotoService>();
        photoService
            .Setup(s => s.RemoveAsync(product, groupId, It.IsAny<CancellationToken>()))
            .Callback<Product, Guid, CancellationToken>((owner, id, _) =>
            {
                foreach (ProductPhoto photo in owner.Photos.Where(p => p.GroupId == id))
                {
                    photo.Status = ProductPhotoStatus.Removed;
                }
            })
            .Returns(Task.CompletedTask);
        DeleteProductPhotoCommandHandler handler = BuildDeleteHandler(repository, photoService);

        ProductPhotosResponse response = await handler.Handle(
            new DeleteProductPhotoCommand { ProductId = product.Id, GroupId = groupId },
            CancellationToken.None);

        photoService.Verify(s => s.RemoveAsync(product, groupId, It.IsAny<CancellationToken>()), Times.Once);
        response.Photos.Should().BeEmpty();
    }

    // ---------- Reorder ----------

    [Fact]
    public async Task Reorder_ProductMissing_ThrowsNotFound()
    {
        Mock<IProductRepository> repository = new Mock<IProductRepository>();
        repository.Setup(r => r.GetWithPhotosByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Product?)null);
        Mock<IManualProductPhotoService> photoService = new Mock<IManualProductPhotoService>();
        ReorderProductPhotosCommandHandler handler = BuildReorderHandler(repository, photoService);

        Func<Task> act = () => handler.Handle(
            new ReorderProductPhotosCommand { ProductId = Guid.NewGuid(), GroupIds = new List<Guid>() },
            CancellationToken.None);

        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
    }

    [Fact]
    public async Task Reorder_Success_PassesOrderAndReturnsGallery()
    {
        Product product = BuildProduct(ProductStatus.Active);
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        product.Photos.Add(BuildPhoto(first, 1, ProductPhoto.LargeSizeVariant, DateTimeOffset.UtcNow));
        product.Photos.Add(BuildPhoto(second, 2, ProductPhoto.LargeSizeVariant, DateTimeOffset.UtcNow));
        Mock<IProductRepository> repository = BuildRepository(product);
        Mock<IManualProductPhotoService> photoService = new Mock<IManualProductPhotoService>();
        photoService
            .Setup(s => s.ReorderAsync(product, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback<Product, IReadOnlyList<Guid>, CancellationToken>((owner, order, _) =>
            {
                for (int i = 0; i < order.Count; i++)
                {
                    foreach (ProductPhoto photo in owner.Photos.Where(p => p.GroupId == order[i]))
                    {
                        photo.DisplayOrder = i + 1;
                    }
                }
            })
            .Returns(Task.CompletedTask);
        ReorderProductPhotosCommandHandler handler = BuildReorderHandler(repository, photoService);

        ProductPhotosResponse response = await handler.Handle(
            new ReorderProductPhotosCommand
            {
                ProductId = product.Id,
                GroupIds = new List<Guid> { second, first },
            },
            CancellationToken.None);

        photoService.Verify(
            s => s.ReorderAsync(
                product,
                It.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { second, first })),
                It.IsAny<CancellationToken>()),
            Times.Once);
        response.Photos.Select(p => p.GroupId).Should().Equal(second, first);
        response.Photos.Select(p => p.DisplayOrder).Should().Equal(1, 2);
    }

    // ---------- Validators and roles ----------

    [Fact]
    public void UploadValidator_RejectsEmptyRequest()
    {
        UploadProductPhotoCommandValidator validator = new UploadProductPhotoCommandValidator();

        var result = validator.Validate(new UploadProductPhotoCommand { FileName = "photo.png" });

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void UploadValidator_RejectsTooLongFileNameAndAcceptsValidRequest()
    {
        UploadProductPhotoCommandValidator validator = new UploadProductPhotoCommandValidator();

        validator.Validate(new UploadProductPhotoCommand
        {
            ProductId = Guid.NewGuid(),
            FileName = new string('a', 256),
            Content = new MemoryStream(new byte[] { 1 }),
        }).IsValid.Should().BeFalse();

        validator.Validate(new UploadProductPhotoCommand
        {
            ProductId = Guid.NewGuid(),
            FileName = "photo.png",
            Content = new MemoryStream(new byte[] { 1 }),
        }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void ReorderValidator_RejectsDuplicatesAndAcceptsDistinct()
    {
        ReorderProductPhotosCommandValidator validator = new ReorderProductPhotosCommandValidator();
        Guid id = Guid.NewGuid();

        validator.Validate(new ReorderProductPhotosCommand
        {
            ProductId = Guid.NewGuid(),
            GroupIds = new List<Guid> { id, id },
        }).IsValid.Should().BeFalse();

        validator.Validate(new ReorderProductPhotosCommand
        {
            ProductId = Guid.NewGuid(),
            GroupIds = new List<Guid> { id, Guid.NewGuid() },
        }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void PhotoCommands_AllowManagerAndAdministrator()
    {
        new UploadProductPhotoCommand().AllowedRoles.Should().BeEquivalentTo(new[] { Role.Manager, Role.Administrator });
        new DeleteProductPhotoCommand().AllowedRoles.Should().BeEquivalentTo(new[] { Role.Manager, Role.Administrator });
        new ReorderProductPhotosCommand().AllowedRoles.Should().BeEquivalentTo(new[] { Role.Manager, Role.Administrator });
    }

    private static UploadProductPhotoCommandHandler BuildUploadHandler(
        Mock<IProductRepository> repository,
        Mock<IManualProductPhotoService> photoService)
    {
        return new UploadProductPhotoCommandHandler(repository.Object, photoService.Object, BuildUrlService());
    }

    private static DeleteProductPhotoCommandHandler BuildDeleteHandler(
        Mock<IProductRepository> repository,
        Mock<IManualProductPhotoService> photoService)
    {
        return new DeleteProductPhotoCommandHandler(repository.Object, photoService.Object, BuildUrlService());
    }

    private static ReorderProductPhotosCommandHandler BuildReorderHandler(
        Mock<IProductRepository> repository,
        Mock<IManualProductPhotoService> photoService)
    {
        return new ReorderProductPhotosCommandHandler(repository.Object, photoService.Object, BuildUrlService());
    }

    private static IProductPhotoService BuildUrlService()
    {
        Mock<IProductPhotoService> urlService = new Mock<IProductPhotoService>();
        urlService.Setup(s => s.GetPublicUrl(It.IsAny<string>()))
            .Returns<string>(key => "https://cdn.test/" + key);
        return urlService.Object;
    }

    private static Mock<IProductRepository> BuildRepository(Product product)
    {
        Mock<IProductRepository> repository = new Mock<IProductRepository>();
        repository.Setup(r => r.GetWithPhotosByIdAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);
        return repository;
    }

    private static Product BuildProduct(ProductStatus status)
    {
        Product product = new Product
        {
            Id = Guid.NewGuid(),
            Code = "P-000001",
            Sku = "SKU-001",
            Name = "Товар",
            CreatedAt = DateTimeOffset.UtcNow,
        };

        if (status == ProductStatus.Archived)
        {
            product.TryArchive(DateTimeOffset.UtcNow);
        }
        else if (status == ProductStatus.Deleted)
        {
            product.TryCompleteDeletion(DateTimeOffset.UtcNow);
        }

        return product;
    }

    private static ProductPhoto BuildPhoto(Guid groupId, int displayOrder, string sizeVariant, DateTimeOffset now)
    {
        return new ProductPhoto
        {
            Id = Guid.NewGuid(),
            GroupId = groupId,
            DisplayOrder = displayOrder,
            SizeVariant = sizeVariant,
            StorageKey = "product-photos/test/" + Guid.NewGuid().ToString("N") + ".webp",
            OriginalFileName = "photo.webp",
            ContentType = "image/webp",
            SizeBytes = 64,
            Source = MarketplacePhotoSources.Manual,
            ExternalId = "manual:" + groupId.ToString("N") + ":" + sizeVariant,
            Status = ProductPhotoStatus.Uploaded,
            CreatedAt = now,
        };
    }
}
