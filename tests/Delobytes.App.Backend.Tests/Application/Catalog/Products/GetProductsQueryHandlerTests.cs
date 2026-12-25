// GetProductsQueryHandlerTests.cs

using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Stores;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Products;

/// <summary>
/// Tests for GetProductsQueryHandler.
/// Validates the mandatory paging contract: a null page serves the first page with the default
/// size, a supplied page drives Skip/Take and clamping, sortBy/sortDir resolve through the handler
/// before reaching the repository, and status/search/includeCounts are passed through. The handler
/// also maps the list read model: a single thumbnail, channel link identities and no barcodes.
/// </summary>
public class GetProductsQueryHandlerTests
{
    private readonly Mock<IProductReadStore> _repositoryMock;
    private readonly Mock<IProductPhotoService> _photoServiceMock;
    private readonly GetProductsQueryHandler _handler;

    public GetProductsQueryHandlerTests()
    {
        _repositoryMock = new Mock<IProductReadStore>();
        _photoServiceMock = new Mock<IProductPhotoService>();
        _handler = new GetProductsQueryHandler(_repositoryMock.Object, _photoServiceMock.Object);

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
            .ReturnsAsync((0, new List<ProductListRow>()));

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
        List<ProductListRow> rows = new() { BuildRow(), BuildRow(), BuildRow() };
        _repositoryMock
            .Setup(r => r.GetListPageAsync(
                null,
                0,
                50,
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>(),
                It.IsAny<bool>()))
            .ReturnsAsync((rows.Count, rows));

        // Act
        GetProductsResponse response = await _handler.Handle(new GetProductsQuery(), CancellationToken.None);

        // Assert
        response.Items.Should().HaveCount(3);
        response.TotalCount.Should().Be(3);
        response.Page.Should().Be(1);
        response.PageSize.Should().Be(50);

        _repositoryMock.Verify(
            r => r.GetListPageAsync(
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
            r => r.GetListPageAsync(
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
            r => r.GetListPageAsync(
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
            r => r.GetListPageAsync(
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
            r => r.GetListPageAsync(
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
            r => r.GetListPageAsync(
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
            r => r.GetListPageAsync(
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
            r => r.GetListPageAsync(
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
    public async Task Handle_ListRow_MapsChannelLinkIdentityWithoutBarcodes()
    {
        Guid channelId = Guid.NewGuid();
        ProductListRow row = BuildRow();
        row.Code = "P-000042";
        row.ChannelLinks.Add(new ProductListChannelLinkRow
        {
            ProductId = row.Id,
            ChannelId = channelId,
            ChannelName = "Ozon",
            ChannelCode = "ozon",
            ExternalProductId = "1088660899",
            ExternalSku = "квр-10",
            Name = "Channel name",
            Description = "Channel description",
            IsActive = true,
        });

        _repositoryMock
            .Setup(r => r.GetListPageAsync(
                null,
                0,
                50,
                null,
                false,
                It.IsAny<CancellationToken>(),
                null,
                false))
            .ReturnsAsync((1, new List<ProductListRow> { row }));

        GetProductsResponse response = await _handler.Handle(new GetProductsQuery(), CancellationToken.None);

        ProductItem item = response.Items.Should().ContainSingle().Subject;
        item.Code.Should().Be("P-000042");
        item.Barcodes.Should().BeNull("the list renders no barcodes and does not read them");

        ProductChannelLinkDto link = item.ChannelLinks.Should().ContainSingle().Subject;
        link.ChannelName.Should().Be("Ozon");
        link.ChannelCode.Should().Be("ozon");
        link.Name.Should().Be("Channel name");
        link.Description.Should().Be("Channel description");
        link.ExternalProductId.Should().Be("1088660899");
        link.ExternalSku.Should().Be("квр-10");
        link.PackingUnit.Should().BeNull("the list does not load channel units by design");
        link.Barcodes.Should().BeNull("the list renders identifiers only and does not load channel barcodes");
        link.Photos.Should().BeNull("the list does not load channel galleries");
    }

    [Fact]
    public async Task Handle_ListRowWithThumbnail_MapsOnePhotoWithPublicUrl()
    {
        // Arrange: the read model carries the storage key; the handler builds the public URL.
        ProductListRow row = BuildRow();
        ProductListPhotoRow thumbnail = new()
        {
            ProductId = row.Id,
            Id = Guid.NewGuid(),
            DisplayOrder = 1,
            SizeVariant = "thumbnail",
            StorageKey = "product-photos/tenant/product/thumb.webp",
            Width = 240,
            Height = 320,
        };
        row.Thumbnail = thumbnail;

        _photoServiceMock
            .Setup(s => s.GetPublicUrl(thumbnail.StorageKey))
            .Returns("https://storage.example/product-photos/tenant/product/thumb.webp");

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

        // Act
        GetProductsResponse response = await _handler.Handle(new GetProductsQuery(), CancellationToken.None);

        // Assert
        ProductPhotoDto photo = response.Items.Should().ContainSingle().Subject.Photos.Should().ContainSingle().Subject;
        photo.Id.Should().Be(row.Thumbnail.Id);
        photo.DisplayOrder.Should().Be(1);
        photo.SizeVariant.Should().Be("thumbnail");
        photo.Url.Should().Be("https://storage.example/product-photos/tenant/product/thumb.webp");
        photo.Width.Should().Be(240);
        photo.Height.Should().Be(320);
    }

    [Fact]
    public async Task Handle_ListRowWithoutThumbnail_ReturnsEmptyPhotoList()
    {
        // Arrange: no thumbnail means "no picture", not a null collection.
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
            .ReturnsAsync((1, new List<ProductListRow> { BuildRow() }));

        // Act
        GetProductsResponse response = await _handler.Handle(new GetProductsQuery(), CancellationToken.None);

        // Assert
        response.Items.Should().ContainSingle().Which.Photos.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_WorkRateCoverageFlag_IsTakenFromTheReadModel()
    {
        // The repository resolves the flag for the page; the handler must not re-read the rates.
        ProductListRow covered = BuildRow();
        covered.HasActiveWorkRate = true;
        ProductListRow uncovered = BuildRow();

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
            .ReturnsAsync((2, new List<ProductListRow> { covered, uncovered }));

        // Act
        GetProductsResponse response = await _handler.Handle(
            new GetProductsQuery { IncludeWorkRateCoverage = true },
            CancellationToken.None);

        // Assert
        response.Items.Should().Contain(i => i.Id == covered.Id && i.HasActiveWorkRate);
        response.Items.Should().Contain(i => i.Id == uncovered.Id && !i.HasActiveWorkRate);
    }

    private static ProductListRow BuildRow()
    {
        return new ProductListRow
        {
            Id = Guid.NewGuid(),
            Code = "P-" + Guid.NewGuid().ToString("N")[..6],
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            Name = "Test product",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
