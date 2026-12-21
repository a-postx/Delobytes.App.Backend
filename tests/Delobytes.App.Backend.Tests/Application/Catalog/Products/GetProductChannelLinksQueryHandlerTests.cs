using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Catalog;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Products;

/// <summary>
/// Tests the channel-owned content the channels tab reads: the barcodes and photos a channel reports,
/// the dimensions of its own packing unit, and the ordering the tab renders them in. This content is
/// deliberately not part of the product card, so it is asserted here rather than there.
/// </summary>
public class GetProductChannelLinksQueryHandlerTests
{
    private readonly Mock<IProductRepository> _repositoryMock;
    private readonly Mock<IProductPhotoService> _photoServiceMock;
    private readonly GetProductChannelLinksQueryHandler _handler;

    public GetProductChannelLinksQueryHandlerTests()
    {
        _repositoryMock = new Mock<IProductRepository>();
        _photoServiceMock = new Mock<IProductPhotoService>();
        _handler = new GetProductChannelLinksQueryHandler(_repositoryMock.Object, _photoServiceMock.Object);

        _photoServiceMock
            .Setup(service => service.GetPublicUrl(It.IsAny<string>()))
            .Returns<string>(storageKey => "https://cdn.test/" + storageKey);
    }

    [Fact]
    public async Task Handle_ReturnsTheBarcodesAndPhotosTheChannelReports()
    {
        // Arrange
        Guid channelId = Guid.NewGuid();
        Product product = BuildProduct();

        ChannelProduct link = BuildLink(product.Id, channelId, "Wildberries", "wildberries", "1088660899");
        link.Barcodes.Add(BuildBarcode(link.Id, "4600000000002", "EAN13"));
        link.Barcodes.Add(BuildBarcode(link.Id, "4600000000001", "wildberries"));

        link.Photos.Add(BuildPhoto(1, "large", "product-photos/1-large.webp", ProductPhotoStatus.Uploaded));
        link.Photos.Add(BuildPhoto(1, "thumbnail", "product-photos/1-thumb.webp", ProductPhotoStatus.Uploaded));
        link.Photos.Add(BuildPhoto(2, "thumbnail", "product-photos/2-thumb.webp", ProductPhotoStatus.Uploaded));
        link.Photos.Add(BuildPhoto(3, "thumbnail", "product-photos/3-removed.webp", ProductPhotoStatus.Removed));

        product.ChannelProducts.Add(link);

        _repositoryMock
            .Setup(repository => repository.GetWithChannelLinkDetailsAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        // Act
        GetProductChannelLinksResponse response = await _handler.Handle(
            new GetProductChannelLinksQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        ProductChannelLinkDto dto = response.Items.Should().ContainSingle().Subject;

        dto.ChannelId.Should().Be(channelId);
        dto.ChannelName.Should().Be("Wildberries");
        dto.ChannelCode.Should().Be("wildberries");
        dto.ExternalProductId.Should().Be("1088660899");

        dto.Barcodes.Should().HaveCount(2);
        dto.Barcodes!.Select(barcode => barcode.Value).Should().Equal("4600000000001", "4600000000002");

        dto.Photos.Should().HaveCount(3, "a removed photo is not shown");
        dto.Photos!.Select(photo => photo.DisplayOrder).Should().Equal(1, 1, 2);
        dto.Photos!.Select(photo => photo.SizeVariant).Should().Equal("thumbnail", "large", "thumbnail");
        dto.Photos!.Should().OnlyContain(photo => photo.Url.StartsWith("https://cdn.test/", StringComparison.Ordinal));

        _repositoryMock.Verify(
            repository => repository.GetWithChannelLinkDetailsAsync(product.Id, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ReturnsTheCardStatusReportedByTheChannel()
    {
        // Arrange
        Guid channelId = Guid.NewGuid();
        Product product = BuildProduct();
        ChannelProduct link = BuildLink(product.Id, channelId, "Ozon", "ozon", "987654321");
        link.IsActive = true;
        link.Status = ChannelProductStatus.Archived;
        link.ExternalStatus = "ARCHIVED";
        product.ChannelProducts.Add(link);

        _repositoryMock
            .Setup(repository => repository.GetWithChannelLinkDetailsAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        // Act
        GetProductChannelLinksResponse response = await _handler.Handle(
            new GetProductChannelLinksQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        ProductChannelLinkDto dto = response.Items.Should().ContainSingle().Subject;
        dto.IsActive.Should().BeTrue("the archived card still exists in the channel");
        dto.Status.Should().Be(ChannelProductStatus.Archived);
        dto.ExternalStatus.Should().Be("ARCHIVED");
    }

    [Fact]
    public async Task Handle_ResolvesThePackingUnitOfTheLinkChannel()
    {
        // Arrange
        Guid channelId = Guid.NewGuid();
        Product product = BuildProduct();

        product.PackingUnits.Add(BuildPackingUnit(product.Id, channelId: null, lengthCm: 10m));
        product.PackingUnits.Add(BuildPackingUnit(product.Id, channelId, lengthCm: 40m));

        product.ChannelProducts.Add(BuildLink(product.Id, channelId, "Ozon", "ozon", "987654321"));

        _repositoryMock
            .Setup(repository => repository.GetWithChannelLinkDetailsAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        // Act
        GetProductChannelLinksResponse response = await _handler.Handle(
            new GetProductChannelLinksQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        ProductChannelLinkDto dto = response.Items.Should().ContainSingle().Subject;

        dto.PackingUnit.Should().NotBeNull();
        dto.PackingUnit!.LengthCm.Should().Be(40m, "the link carries the unit its own channel reported");
    }

    [Fact]
    public async Task Handle_WhenTheChannelReportedNoUnit_ReturnsNullDimensions()
    {
        // Arrange
        Guid channelId = Guid.NewGuid();
        Product product = BuildProduct();

        product.PackingUnits.Add(BuildPackingUnit(product.Id, channelId: null, lengthCm: 10m));
        product.ChannelProducts.Add(BuildLink(product.Id, channelId, "Ozon", "ozon", "987654321"));

        _repositoryMock
            .Setup(repository => repository.GetWithChannelLinkDetailsAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        // Act
        GetProductChannelLinksResponse response = await _handler.Handle(
            new GetProductChannelLinksQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        response.Items.Should().ContainSingle().Which.PackingUnit.Should().BeNull(
            "the canonical unit must not stand in for a unit the channel never reported");
    }

    [Fact]
    public async Task Handle_OrdersLinksByChannelName()
    {
        // Arrange
        Product product = BuildProduct();
        product.ChannelProducts.Add(BuildLink(product.Id, Guid.NewGuid(), "Ozon", "ozon", "2"));
        product.ChannelProducts.Add(BuildLink(product.Id, Guid.NewGuid(), "Wildberries", "wildberries", "1"));

        _repositoryMock
            .Setup(repository => repository.GetWithChannelLinkDetailsAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        // Act
        GetProductChannelLinksResponse response = await _handler.Handle(
            new GetProductChannelLinksQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        response.Items.Select(item => item.ChannelName).Should().Equal("Ozon", "Wildberries");
    }

    [Fact]
    public async Task Handle_UnknownProduct_ThrowsProductNotFound()
    {
        // Arrange
        _repositoryMock
            .Setup(repository => repository.GetWithChannelLinkDetailsAsync(
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Product?)null);

        // Act
        Func<Task> act = () => _handler.Handle(
            new GetProductChannelLinksQuery { ProductId = Guid.NewGuid() },
            CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
    }

    private static Product BuildProduct()
    {
        return new Product
        {
            Id = Guid.NewGuid(),
            Code = "P-000001",
            Sku = "SKU-001",
            Name = "Test product",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static ChannelProduct BuildLink(
        Guid productId,
        Guid channelId,
        string channelName,
        string channelCode,
        string externalProductId)
    {
        return new ChannelProduct
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            ChannelId = channelId,
            ExternalProductId = externalProductId,
            ExternalSku = "квр-10",
            Name = "Channel name",
            Description = "Channel description",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            Channel = new Channel
            {
                Id = channelId,
                Name = channelName,
                Code = channelCode,
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            },
        };
    }

    private static ChannelProductBarcode BuildBarcode(Guid linkId, string value, string type)
    {
        return new ChannelProductBarcode
        {
            Id = Guid.NewGuid(),
            ChannelProductId = linkId,
            Value = value,
            Type = type,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static ChannelProductPhoto BuildPhoto(
        int displayOrder,
        string sizeVariant,
        string storageKey,
        ProductPhotoStatus status)
    {
        return new ChannelProductPhoto
        {
            Id = Guid.NewGuid(),
            ExternalId = $"{displayOrder}_{sizeVariant}",
            DisplayOrder = displayOrder,
            SizeVariant = sizeVariant,
            StorageKey = storageKey,
            ContentType = "image/webp",
            SizeBytes = 128,
            Source = "Wildberries",
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static PackingUnit BuildPackingUnit(Guid productId, Guid? channelId, decimal lengthCm)
    {
        return new PackingUnit
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            ChannelId = channelId,
            LengthCm = lengthCm,
            WidthCm = 20m,
            HeightCm = 30m,
            WeightKg = 1m,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
