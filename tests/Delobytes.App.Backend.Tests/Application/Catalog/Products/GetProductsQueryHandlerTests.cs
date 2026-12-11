// GetProductsQueryHandlerTests.cs

using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Products;

/// <summary>
/// Tests for GetProductsQueryHandler.
/// Validates the mandatory paging contract: a null page serves the first page with the default
/// size, a supplied page drives Skip/Take and clamping, sortBy/sortDir resolve through the handler
/// before reaching the repository, and status/search/includeCounts are passed through.
/// </summary>
public class GetProductsQueryHandlerTests
{
    private readonly Mock<IProductRepository> _repositoryMock;
    private readonly Mock<IProductPhotoService> _photoServiceMock;
    private readonly GetProductsQueryHandler _handler;

    public GetProductsQueryHandlerTests()
    {
        _repositoryMock = new Mock<IProductRepository>();
        _photoServiceMock = new Mock<IProductPhotoService>();
        _handler = new GetProductsQueryHandler(_repositoryMock.Object, _photoServiceMock.Object);

        _repositoryMock
            .Setup(r => r.GetPagedAsync(
                It.IsAny<ProductStatus?>(),
                It.IsAny<int?>(),
                It.IsAny<int?>(),
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()))
            .ReturnsAsync((0, new List<Product>()));

        _repositoryMock
            .Setup(r => r.GetStatusCountsAsync(
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((0, 0, 0));
    }

    [Fact]
    public async Task Handle_NoPage_ServesFirstPageInsteadOfTheWholeCatalog()
    {
        // Arrange: the default page size is 50, so an omitted page must still bound the response.
        List<Product> products = new() { BuildProduct(), BuildProduct(), BuildProduct() };
        _repositoryMock
            .Setup(r => r.GetPagedAsync(
                null,
                0,
                50,
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()))
            .ReturnsAsync((products.Count, products));

        // Act
        GetProductsResponse response = await _handler.Handle(new GetProductsQuery(), CancellationToken.None);

        // Assert
        response.Items.Should().HaveCount(3);
        response.TotalCount.Should().Be(3);
        response.Page.Should().Be(1);
        response.PageSize.Should().Be(50);

        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                null,
                0,
                50,
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_PageAndPageSizeGiven_ComputesSkipAndTake()
    {
        // Arrange: page 2, size 10 -> skip 10, take 10.
        GetProductsQuery query = new() { Page = 2, PageSize = 10 };

        // Act
        await _handler.Handle(query, CancellationToken.None);

        // Assert
        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                null,
                10,
                10,
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()),
            Times.Once);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(10000, 200)]
    [InlineData(-5, 1)]
    public async Task Handle_PageSizeOutOfRange_IsClampedTo1Or200(int requestedPageSize, int expectedPageSize)
    {
        // Arrange
        GetProductsQuery query = new() { Page = 1, PageSize = requestedPageSize };

        // Act
        GetProductsResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.PageSize.Should().Be(expectedPageSize);
        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                null,
                0,
                expectedPageSize,
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()),
            Times.Once);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task Handle_NegativeOrZeroPage_IsTreatedAsPage1(int requestedPage)
    {
        // Arrange
        GetProductsQuery query = new() { Page = requestedPage, PageSize = 50 };

        // Act
        GetProductsResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.Page.Should().Be(1);
        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                null,
                0,
                50,
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()),
            Times.Once);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("sku")]
    [InlineData("status")]
    [InlineData("createdAt")]
    [InlineData("unknownColumn")]
    [InlineData(null)]
    public async Task Handle_SortByIsForwardedVerbatim_RepositoryOwnsTheWhitelist(string? sortBy)
    {
        // The handler does not validate sortBy itself -- resolving against the whitelist
        // (and falling back to name) is the repository's job, exercised by its own tests.
        // Here we only confirm the handler passes the raw value through unchanged.
        GetProductsQuery query = new() { SortBy = sortBy };

        await _handler.Handle(query, CancellationToken.None);

        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                It.IsAny<ProductStatus?>(),
                It.IsAny<int?>(),
                It.IsAny<int?>(),
                sortBy,
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()),
            Times.Once);
    }

    [Theory]
    [InlineData("desc", true)]
    [InlineData("DESC", true)]
    [InlineData("asc", false)]
    [InlineData("ASC", false)]
    [InlineData(null, false)]
    [InlineData("sideways", false)]
    public async Task Handle_SortDirResolvesToDescendingFlag_AnythingOtherThanDescIsAscending(
        string? sortDir, bool expectedDescending)
    {
        GetProductsQuery query = new() { SortDir = sortDir };

        await _handler.Handle(query, CancellationToken.None);

        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                It.IsAny<ProductStatus?>(),
                It.IsAny<int?>(),
                It.IsAny<int?>(),
                It.IsAny<string?>(),
                expectedDescending,
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_IncludeCountsTrue_PopulatesStatusCountsFromRepository()
    {
        // Arrange
        _repositoryMock
            .Setup(r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()))
            .ReturnsAsync((5, 2, 7));

        GetProductsQuery query = new() { IncludeCounts = true };

        // Act
        GetProductsResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.StatusCounts.Should().NotBeNull();
        response.StatusCounts!.Active.Should().Be(5);
        response.StatusCounts.Archived.Should().Be(2);
        response.StatusCounts.All.Should().Be(7);

        _repositoryMock.Verify(
            r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_IncludeCountsFalse_LeavesStatusCountsNullAndSkipsTheExtraQuery()
    {
        // Arrange
        GetProductsQuery query = new() { IncludeCounts = false };

        // Act
        GetProductsResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.StatusCounts.Should().BeNull();
        _repositoryMock.Verify(
            r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_StatusFilterGiven_IsForwardedToRepository()
    {
        // Arrange
        GetProductsQuery query = new() { Status = ProductStatus.Archived };

        // Act
        await _handler.Handle(query, CancellationToken.None);

        // Assert
        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                ProductStatus.Archived,
                It.IsAny<int?>(),
                It.IsAny<int?>(),
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()),
            Times.Once);
    }

    [Theory]
    [InlineData("widget")]
    [InlineData("  widget  ")]
    [InlineData(null)]
    public async Task Handle_SearchIsForwardedVerbatim_BothToTheListAndToTheCounters(string? search)
    {
        // The handler does not trim or otherwise rewrite the term -- normalisation lives in the
        // repository. It only has to make sure the counters are queried with the same term as
        // the list, otherwise the tabs would show numbers for a different result set.
        GetProductsQuery query = new() { Search = search, IncludeCounts = true };

        await _handler.Handle(query, CancellationToken.None);

        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                It.IsAny<ProductStatus?>(),
                It.IsAny<int?>(),
                It.IsAny<int?>(),
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                search,
                It.IsAny<bool>()),
            Times.Once);

        _repositoryMock.Verify(
            r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), search),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ProductWithCodeAndChannelLink_ProjectsCodeAndChannelFieldsWithNullUnit()
    {
        Guid channelId = Guid.NewGuid();

        Product product = BuildProduct();
        product.Code = "P-000042";
        product.ChannelProducts.Add(new ChannelProduct
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            ChannelId = channelId,
            ExternalProductId = "1088660899",
            ExternalSku = "квр-10",
            Name = "Channel name",
            Description = "Channel description",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
            Channel = new Channel
            {
                Id = channelId,
                Name = "Ozon",
                Code = "ozon",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            },
        });

        _repositoryMock
            .Setup(r => r.GetPagedAsync(
                null,
                0,
                50,
                null,
                false,
                It.IsAny<CancellationToken>(),
                null,
                false))
            .ReturnsAsync((1, new List<Product> { product }));

        GetProductsResponse response = await _handler.Handle(new GetProductsQuery(), CancellationToken.None);

        ProductItem item = response.Items.Should().ContainSingle().Subject;
        item.Code.Should().Be("P-000042");

        ProductChannelLinkDto link = item.ChannelLinks.Should().ContainSingle().Subject;
        link.Name.Should().Be("Channel name");
        link.Description.Should().Be("Channel description");
        link.ExternalProductId.Should().Be("1088660899");
        link.ExternalSku.Should().Be("квр-10");
        link.PackingUnit.Should().BeNull("the list does not load channel units by design");
        link.Barcodes.Should().BeNull("the list renders identifiers only and does not load channel barcodes");
        link.Photos.Should().BeNull("the list does not load channel galleries");
    }

    private static Product BuildProduct()
    {
        return new Product
        {
            Id = Guid.NewGuid(),
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            Name = "Test product",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
