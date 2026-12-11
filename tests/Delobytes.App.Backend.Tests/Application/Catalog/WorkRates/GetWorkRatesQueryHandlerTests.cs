using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Queries.WorkRates;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.WorkRates;

/// <summary>
/// Tests for GetWorkRatesQueryHandler.
/// Validates the mandatory paging contract: a null page serves the first page with the default
/// size, a supplied page drives Skip/Take and clamping, the status/search filters are forwarded,
/// and includeCounts adds per-status totals over the searched set.
/// </summary>
public class GetWorkRatesQueryHandlerTests
{
    private readonly Mock<IWorkRateRepository> _repositoryMock = new();
    private readonly Mock<IWorkRateVersionRepository> _versionRepositoryMock = new();

    private GetWorkRatesQueryHandler BuildHandler()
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
            .ReturnsAsync((0, (IReadOnlyList<WorkRate>)new List<WorkRate>()));

        _versionRepositoryMock
            .Setup(r => r.GetActiveByWorkRateIdsAsync(
                It.IsAny<IReadOnlyList<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, WorkRateVersion>());

        _repositoryMock
            .Setup(r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()))
            .ReturnsAsync((0, 0, 0));

        return new GetWorkRatesQueryHandler(_repositoryMock.Object, _versionRepositoryMock.Object);
    }

    [Fact]
    public async Task Handle_NoPage_ServesFirstPageInsteadOfTheWholeCatalog()
    {
        // The default page size is 50, so an omitted page must still bound the response.
        GetWorkRatesQueryHandler handler = BuildHandler();

        WorkRate workRate = BuildWorkRate();
        _repositoryMock
            .Setup(r => r.GetPagedAsync(
                null,
                null,
                0,
                50,
                null,
                false,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((1, (IReadOnlyList<WorkRate>)new List<WorkRate> { workRate }));

        GetWorkRatesResponse response = await handler.Handle(new GetWorkRatesQuery(), CancellationToken.None);

        response.Items.Should().ContainSingle().Which.Id.Should().Be(workRate.Id);
        response.TotalCount.Should().Be(1);
        response.Page.Should().Be(1);
        response.PageSize.Should().Be(50);
    }

    [Fact]
    public async Task Handle_PageAndPageSizeGiven_ComputesSkipAndTake()
    {
        GetWorkRatesQuery query = new() { Page = 3, PageSize = 20, SortBy = "createdAt", SortDir = "desc" };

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
        GetWorkRatesQuery query = new() { Page = 1, PageSize = requestedPageSize };

        GetWorkRatesResponse response = await BuildHandler().Handle(query, CancellationToken.None);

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
        GetWorkRatesQuery query = new() { IsActive = false, Search = "  сборка  " };

        await BuildHandler().Handle(query, CancellationToken.None);

        _repositoryMock.Verify(
            r => r.GetPagedAsync(
                false,
                "  сборка  ",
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
        GetWorkRatesQueryHandler handler = BuildHandler();

        _repositoryMock
            .Setup(r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), "сборка"))
            .ReturnsAsync((5, 2, 7));

        GetWorkRatesQuery query = new() { Search = "сборка", IncludeCounts = true };

        GetWorkRatesResponse response = await handler.Handle(query, CancellationToken.None);

        response.StatusCounts.Should().NotBeNull();
        response.StatusCounts!.Active.Should().Be(5);
        response.StatusCounts.Inactive.Should().Be(2);
        response.StatusCounts.All.Should().Be(7);
    }

    [Fact]
    public async Task Handle_IncludeCountsFalse_LeavesStatusCountsNullAndSkipsTheExtraQuery()
    {
        GetWorkRatesResponse response = await BuildHandler().Handle(new GetWorkRatesQuery(), CancellationToken.None);

        response.StatusCounts.Should().BeNull();
        _repositoryMock.Verify(
            r => r.GetStatusCountsAsync(It.IsAny<CancellationToken>(), It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_MapsActiveVersionOntoTheRow()
    {
        GetWorkRatesQueryHandler handler = BuildHandler();

        WorkRate workRate = BuildWorkRate();
        WorkRateVersion activeVersion = new()
        {
            Id = Guid.NewGuid(),
            WorkRateId = workRate.Id,
            DailyWage = 2500m,
            ValidFrom = new DateOnly(2026, 3, 12),
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        _repositoryMock
            .Setup(r => r.GetPagedAsync(
                It.IsAny<bool?>(),
                It.IsAny<string?>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((1, (IReadOnlyList<WorkRate>)new List<WorkRate> { workRate }));

        _versionRepositoryMock
            .Setup(r => r.GetActiveByWorkRateIdsAsync(
                It.IsAny<IReadOnlyList<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, WorkRateVersion> { [workRate.Id] = activeVersion });

        GetWorkRatesResponse response = await handler.Handle(new GetWorkRatesQuery(), CancellationToken.None);

        WorkRateItem item = response.Items.Should().ContainSingle().Which;
        item.DailyWage.Should().Be(2500m);
        item.ValidFrom.Should().Be(new DateOnly(2026, 3, 12));
        item.ActiveVersion.Should().NotBeNull();
        item.ActiveVersion!.DailyWage.Should().Be(2500m);
    }

    private static WorkRate BuildWorkRate()
    {
        return new WorkRate
        {
            Id = Guid.NewGuid(),
            Name = "Сборка",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
