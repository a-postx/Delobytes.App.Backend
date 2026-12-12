using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Queries.Suppliers;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Suppliers;

/// <summary>
/// Tests for GetSuppliersQueryHandler.
/// Validates the mandatory paging contract: a null page serves the first page with the default
/// size, a supplied page drives Skip/Take and clamping, the status/search filters are forwarded,
/// and includeCounts adds per-status totals over the searched set.
/// </summary>
public class GetSuppliersQueryHandlerTests
{
    private readonly Mock<ISupplierRepository> _repositoryMock = new();

    private GetSuppliersQueryHandler BuildHandler()
    {
        _repositoryMock
            .Setup(r => r.GetPagedAsync(
                It.IsAny<bool?>(),
                It.IsAny<string?>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((0, (IReadOnlyList<Supplier>)new List<Supplier>()));

        _repositoryMock
            .Setup(r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()))
            .ReturnsAsync((0, 0, 0));

        return new GetSuppliersQueryHandler(_repositoryMock.Object);
    }

    [Fact]
    public async Task Handle_NoPage_ServesFirstPageInsteadOfTheWholeCatalog()
    {
        // The default page size is 50, so an omitted page must still bound the response.
        GetSuppliersQueryHandler handler = BuildHandler();

        Supplier supplier = BuildSupplier();
        _repositoryMock
            .Setup(r => r.GetPagedAsync(
                null,
                null,
                0,
                50,
                null,
                false,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((1, (IReadOnlyList<Supplier>)new List<Supplier> { supplier }));

        GetSuppliersResponse response = await handler.Handle(new GetSuppliersQuery(), CancellationToken.None);

        response.Items.Should().ContainSingle().Which.Id.Should().Be(supplier.Id);
        response.TotalCount.Should().Be(1);
        response.Page.Should().Be(1);
        response.PageSize.Should().Be(50);
    }

    [Fact]
    public async Task Handle_PageAndPageSizeGiven_ComputesSkipAndTake()
    {
        GetSuppliersQuery query = new() { Page = 3, PageSize = 20, SortBy = "createdAt", SortDir = "desc" };

        await BuildHandler().Handle(query, CancellationToken.None);

        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                null,
                null,
                40,
                20,
                "createdAt",
                true,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(10000, 200)]
    public async Task Handle_PageSizeOutOfRange_IsClampedTo1Or200(int requestedPageSize, int expectedPageSize)
    {
        GetSuppliersQuery query = new() { Page = 1, PageSize = requestedPageSize };

        GetSuppliersResponse response = await BuildHandler().Handle(query, CancellationToken.None);

        response.PageSize.Should().Be(expectedPageSize);
        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                null,
                null,
                0,
                expectedPageSize,
                null,
                false,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_Filters_AreForwardedVerbatim()
    {
        GetSuppliersQuery query = new() { IsActive = false, Search = "  ромашка  " };

        await BuildHandler().Handle(query, CancellationToken.None);

        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                false,
                "  ромашка  ",
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_IncludeCountsTrue_PopulatesStatusCountsForTheSearchedSet()
    {
        GetSuppliersQueryHandler handler = BuildHandler();

        _repositoryMock
            .Setup(r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), "ромашка"))
            .ReturnsAsync((5, 2, 7));

        GetSuppliersQuery query = new() { Search = "ромашка", IncludeCounts = true };

        GetSuppliersResponse response = await handler.Handle(query, CancellationToken.None);

        response.StatusCounts.Should().NotBeNull();
        response.StatusCounts!.Active.Should().Be(5);
        response.StatusCounts.Inactive.Should().Be(2);
        response.StatusCounts.All.Should().Be(7);
    }

    [Fact]
    public async Task Handle_IncludeCountsFalse_LeavesStatusCountsNullAndSkipsTheExtraQuery()
    {
        GetSuppliersResponse response = await BuildHandler()
            .Handle(new GetSuppliersQuery(), CancellationToken.None);

        response.StatusCounts.Should().BeNull();
        _repositoryMock.Verify(
            r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()),
            Times.Never);
    }

    private static Supplier BuildSupplier()
    {
        return new Supplier
        {
            Id = Guid.NewGuid(),
            Inn = "7743013902",
            Name = "ООО Ромашка",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
