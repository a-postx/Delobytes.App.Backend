using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Stores;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Catalog;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog;

/// <summary>
/// A product linked to a marketplace card (ChannelProduct) must expose that link in both
/// GetProduct and GetProducts so the frontend can render a channel badge and disable editing
/// of fields the import will overwrite. A product without any link must come back with an
/// empty ChannelLinks list, so it stays fully editable.
/// </summary>
public class ProductChannelLinksTests
{
    private readonly Mock<IProductReadStore> _repositoryMock = new();
    private readonly Mock<IProductPhotoService> _photoServiceMock = new();

    public ProductChannelLinksTests()
    {
        _photoServiceMock
            .Setup(s => s.GetPublicUrl(It.IsAny<string>()))
            .Returns((string storageKey) => $"https://storage.example/{storageKey}");
    }

    // ── GetProductQueryHandler ───────────────────────────────────────────

    [Fact]
    public async Task GetProduct_WithChannelProduct_ReturnsChannelLink()
    {
        // Arrange
        Guid channelId = Guid.NewGuid();
        Channel channel = BuildChannel(channelId, "Wildberries", "wildberries");
        Product product = BuildProduct();
        product.ChannelProducts.Add(new ChannelProduct
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            ChannelId = channelId,
            Channel = channel,
            ExternalProductId = "123456789",
            ExternalSku = "SKU-001",
            IsActive = true,
            Status = ChannelProductStatus.Active,
            ExternalStatus = "VISIBLE",
            CreatedAt = DateTimeOffset.UtcNow,
        });

        _repositoryMock
            .Setup(r => r.GetProductCardAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        GetProductQueryHandler handler = new GetProductQueryHandler(_repositoryMock.Object, _photoServiceMock.Object);

        // Act
        GetProductResponse response = await handler.Handle(
            new GetProductQuery { Id = product.Id },
            CancellationToken.None);

        // Assert
        response.ChannelLinks.Should().ContainSingle();
        response.ChannelLinks![0].ChannelId.Should().Be(channelId);
        response.ChannelLinks[0].ChannelName.Should().Be("Wildberries");
        response.ChannelLinks[0].ChannelCode.Should().Be("wildberries");
        response.ChannelLinks[0].ExternalProductId.Should().Be("123456789");
        response.ChannelLinks[0].ExternalSku.Should().Be("SKU-001");
        response.ChannelLinks[0].IsActive.Should().BeTrue();
        response.ChannelLinks[0].Status.Should().Be(ChannelProductStatus.Active);
        response.ChannelLinks[0].ExternalStatus.Should().Be("VISIBLE");
    }

    [Fact]
    public async Task GetProduct_WithoutChannelProduct_ReturnsEmptyChannelLinks()
    {
        // Arrange: a manually created product has no marketplace link and stays editable.
        Product product = BuildProduct();

        _repositoryMock
            .Setup(r => r.GetProductCardAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        GetProductQueryHandler handler = new GetProductQueryHandler(_repositoryMock.Object, _photoServiceMock.Object);

        // Act
        GetProductResponse response = await handler.Handle(
            new GetProductQuery { Id = product.Id },
            CancellationToken.None);

        // Assert
        response.ChannelLinks.Should().BeEmpty();
    }

    [Fact]
    public async Task GetProduct_WithInactiveChannelProduct_StillReturnsLinkButMarkedInactive()
    {
        // Arrange: a link stays visible even when IsActive = false (archived product, or
        // channel product deactivated on deletion) -- only its activity flag changes.
        Guid channelId = Guid.NewGuid();
        Product product = BuildProduct();
        product.ChannelProducts.Add(new ChannelProduct
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            ChannelId = channelId,
            Channel = BuildChannel(channelId, "Ozon", "ozon"),
            ExternalProductId = "987654321",
            IsActive = false,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        _repositoryMock
            .Setup(r => r.GetProductCardAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        GetProductQueryHandler handler = new GetProductQueryHandler(_repositoryMock.Object, _photoServiceMock.Object);

        // Act
        GetProductResponse response = await handler.Handle(
            new GetProductQuery { Id = product.Id },
            CancellationToken.None);

        // Assert
        response.ChannelLinks.Should().ContainSingle();
        response.ChannelLinks![0].IsActive.Should().BeFalse();
    }

    // ── GetProductsQueryHandler ──────────────────────────────────────────

    [Fact]
    public async Task GetProducts_MapsChannelLinksPerProduct_WithoutMixingThemUp()
    {
        // Arrange: the list read model carries the link identities of each product.
        Guid wbChannelId = Guid.NewGuid();
        ProductListRow linkedRow = BuildListRow(name: "Linked product");
        linkedRow.ChannelLinks.Add(new ProductListChannelLinkRow
        {
            ProductId = linkedRow.Id,
            ChannelId = wbChannelId,
            ChannelName = "Wildberries",
            ChannelCode = "wildberries",
            ExternalProductId = "111",
            IsActive = true,
            Status = ChannelProductStatus.Trashed,
            ExternalStatus = "trash",
        });

        ProductListRow manualRow = BuildListRow(name: "Manual product");

        // TotalCount mirrors the returned slice.
        _repositoryMock
            .Setup(r => r.GetListPageAsync(
                It.IsAny<ProductStatus?>(),
                It.IsAny<int?>(),
                It.IsAny<int?>(),
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()))
            .ReturnsAsync((2, new List<ProductListRow> { linkedRow, manualRow }));

        GetProductsQueryHandler handler = new GetProductsQueryHandler(_repositoryMock.Object, _photoServiceMock.Object);

        // Act
        GetProductsResponse response = await handler.Handle(new GetProductsQuery(), CancellationToken.None);

        // Assert
        response.Items.Should().HaveCount(2);

        ProductItem linkedItem = response.Items.Should().ContainSingle(i => i.Id == linkedRow.Id).Which;
        linkedItem.ChannelLinks.Should().ContainSingle();
        linkedItem.ChannelLinks![0].ChannelCode.Should().Be("wildberries");
        linkedItem.ChannelLinks[0].ExternalProductId.Should().Be("111");
        linkedItem.ChannelLinks[0].Status.Should().Be(ChannelProductStatus.Trashed);
        linkedItem.ChannelLinks[0].ExternalStatus.Should().Be("trash");

        ProductItem manualItem = response.Items.Should().ContainSingle(i => i.Id == manualRow.Id).Which;
        manualItem.ChannelLinks.Should().BeEmpty();
    }

    [Fact]
    public async Task GetProducts_ProductWithMultipleChannelLinks_ReturnsOneBadgePerLink()
    {
        // Arrange: the same product can be sold on several marketplaces at once.
        Guid wbChannelId = Guid.NewGuid();
        Guid ozonChannelId = Guid.NewGuid();
        ProductListRow row = BuildListRow();
        row.ChannelLinks.Add(new ProductListChannelLinkRow
        {
            ProductId = row.Id,
            ChannelId = wbChannelId,
            ChannelName = "Wildberries",
            ChannelCode = "wildberries",
            ExternalProductId = "111",
            IsActive = true,
        });
        row.ChannelLinks.Add(new ProductListChannelLinkRow
        {
            ProductId = row.Id,
            ChannelId = ozonChannelId,
            ChannelName = "Ozon",
            ChannelCode = "ozon",
            ExternalProductId = "222",
            IsActive = true,
        });

        _repositoryMock
            .Setup(r => r.GetListPageAsync(
                It.IsAny<ProductStatus?>(),
                It.IsAny<int?>(),
                It.IsAny<int?>(),
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()))
            .ReturnsAsync((1, new List<ProductListRow> { row }));

        GetProductsQueryHandler handler = new GetProductsQueryHandler(_repositoryMock.Object, _photoServiceMock.Object);

        // Act
        GetProductsResponse response = await handler.Handle(new GetProductsQuery(), CancellationToken.None);

        // Assert
        response.Items.Should().ContainSingle().Which.ChannelLinks.Should().HaveCount(2);
    }

    private static ProductListRow BuildListRow(string? name = null)
    {
        return new ProductListRow
        {
            Id = Guid.NewGuid(),
            Code = "P-" + Guid.NewGuid().ToString("N")[..6],
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            Name = name ?? "Test product",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static Product BuildProduct(string? name = null)
    {
        return new Product
        {
            Id = Guid.NewGuid(),
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            Name = name ?? "Test product",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static Channel BuildChannel(Guid id, string name, string? code)
    {
        return new Channel
        {
            Id = id,
            Name = name,
            Code = code,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
