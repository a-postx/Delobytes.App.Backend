using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Queries.ProductWorkRates;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.ProductWorkRates;

/// <summary>
/// Tests for GetProductWorkRatesByProductQueryHandler.
/// Validates the per-product history contract: every version of the requested product is returned
/// in the order the repository produced, the active wage is resolved once for all distinct rates,
/// a rate without an active version reports a zero wage, and an unknown product yields no rows.
/// </summary>
public class GetProductWorkRatesByProductQueryHandlerTests
{
    private readonly Mock<IProductWorkRateRepository> _repositoryMock;
    private readonly Mock<IWorkRateVersionRepository> _versionRepositoryMock;
    private readonly GetProductWorkRatesByProductQueryHandler _handler;

    public GetProductWorkRatesByProductQueryHandlerTests()
    {
        _repositoryMock = new Mock<IProductWorkRateRepository>();
        _versionRepositoryMock = new Mock<IWorkRateVersionRepository>();
        _handler = new GetProductWorkRatesByProductQueryHandler(
            _repositoryMock.Object,
            _versionRepositoryMock.Object);

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ProductWorkRate>());

        _versionRepositoryMock
            .Setup(r => r.GetActiveByWorkRateIdsAsync(
                It.IsAny<IReadOnlyList<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, WorkRateVersion>());
    }

    [Fact]
    public async Task Handle_ReturnsEveryVersionOfTheRequestedProduct()
    {
        // Arrange: two versions of the same product; the handler must not collapse them.
        Product product = BuildProduct("Blue Widget", "SKU-1");
        WorkRate workRate = BuildWorkRate("Сборщик", dailyWage: 2500m);

        List<ProductWorkRate> rates = new()
        {
            BuildRate(product, workRate, new DateOnly(2026, 3, 12), ProductWorkRateStatus.Active),
            BuildRate(product, workRate, new DateOnly(2026, 1, 1), ProductWorkRateStatus.Superseded),
        };

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rates);

        // Act
        GetProductWorkRatesByProductResponse response = await _handler.Handle(
            new GetProductWorkRatesByProductQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        response.Items.Should().HaveCount(2);
        response.Items.Select(i => i.ValidFrom).Should().ContainInOrder(
            new DateOnly(2026, 3, 12),
            new DateOnly(2026, 1, 1));
        response.Items.Should().OnlyContain(i => i.ProductId == product.Id);
    }

    [Fact]
    public async Task Handle_AsksTheRepositoryForTheRequestedProduct()
    {
        // Arrange
        Guid productId = Guid.NewGuid();

        // Act
        await _handler.Handle(
            new GetProductWorkRatesByProductQuery { ProductId = productId },
            CancellationToken.None);

        // Assert
        _repositoryMock.Verify(
            r => r.GetByProductIdAsync(productId, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_MapsProductRateAndStatusFieldsOfEachVersion()
    {
        // Arrange
        Product product = BuildProduct("Blue Widget", "SKU-1");
        WorkRate workRate = BuildWorkRate("Сборщик", dailyWage: 2500m);

        ProductWorkRate removed = BuildRate(
            product,
            workRate,
            new DateOnly(2026, 2, 1),
            ProductWorkRateStatus.Removed);
        removed.RemovedFrom = new DateOnly(2026, 4, 1);

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ProductWorkRate> { removed });

        _versionRepositoryMock
            .Setup(r => r.GetActiveByWorkRateIdsAsync(
                It.IsAny<IReadOnlyList<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, WorkRateVersion>
            {
                [workRate.Id] = workRate.Versions.Single(),
            });

        // Act
        GetProductWorkRatesByProductResponse response = await _handler.Handle(
            new GetProductWorkRatesByProductQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        ProductWorkRateDto item = response.Items.Should().ContainSingle().Which;
        item.ProductName.Should().Be("Blue Widget");
        item.ProductSku.Should().Be("SKU-1");
        item.WorkRateName.Should().Be("Сборщик");
        item.WorkRateDailyWage.Should().Be(2500m);
        item.Status.Should().Be(ProductWorkRateStatus.Removed);
        item.RemovedFrom.Should().Be(new DateOnly(2026, 4, 1));
        item.AssemblyRatePerDay.Should().Be(8);
    }

    [Fact]
    public async Task Handle_ResolvesActiveWageOnceForAllDistinctRates()
    {
        // Arrange: three versions point at two distinct rates, so the batch lookup takes two ids.
        Product product = BuildProduct("Blue Widget", "SKU-1");
        WorkRate first = BuildWorkRate("Сборщик", dailyWage: 2500m);
        WorkRate second = BuildWorkRate("Упаковщик", dailyWage: 1800m);

        List<ProductWorkRate> rates = new()
        {
            BuildRate(product, first, new DateOnly(2026, 3, 12), ProductWorkRateStatus.Active),
            BuildRate(product, first, new DateOnly(2026, 1, 1), ProductWorkRateStatus.Superseded),
            BuildRate(product, second, new DateOnly(2026, 2, 1), ProductWorkRateStatus.Superseded),
        };

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rates);

        _versionRepositoryMock
            .Setup(r => r.GetActiveByWorkRateIdsAsync(
                It.IsAny<IReadOnlyList<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, WorkRateVersion>
            {
                [first.Id] = first.Versions.Single(),
                [second.Id] = second.Versions.Single(),
            });

        // Act
        GetProductWorkRatesByProductResponse response = await _handler.Handle(
            new GetProductWorkRatesByProductQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        response.Items.Should().HaveCount(3);
        response.Items.Where(i => i.WorkRateId == first.Id)
            .Should().OnlyContain(i => i.WorkRateDailyWage == 2500m);
        response.Items.Where(i => i.WorkRateId == second.Id)
            .Should().OnlyContain(i => i.WorkRateDailyWage == 1800m);

        _versionRepositoryMock.Verify(
            r => r.GetActiveByWorkRateIdsAsync(
                It.Is<IReadOnlyList<Guid>>(ids => ids.Count == 2
                    && ids.Contains(first.Id)
                    && ids.Contains(second.Id)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_RateWithoutActiveWage_ReportsZeroWageAndKeepsTheName()
    {
        // Arrange: an archived rate has no active wage version but is still nameable.
        Product product = BuildProduct("Blue Widget", "SKU-1");
        WorkRate archived = BuildWorkRate("Архивная", dailyWage: null);

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ProductWorkRate>
            {
                BuildRate(product, archived, new DateOnly(2026, 1, 1), ProductWorkRateStatus.Superseded),
            });

        // Act
        GetProductWorkRatesByProductResponse response = await _handler.Handle(
            new GetProductWorkRatesByProductQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        ProductWorkRateDto item = response.Items.Should().ContainSingle().Which;
        item.WorkRateName.Should().Be("Архивная");
        item.WorkRateDailyWage.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_ProductWithoutRates_ReturnsNoItems()
    {
        // Act
        GetProductWorkRatesByProductResponse response = await _handler.Handle(
            new GetProductWorkRatesByProductQuery { ProductId = Guid.NewGuid() },
            CancellationToken.None);

        // Assert
        response.Items.Should().BeEmpty();
    }

    private static Product BuildProduct(string name, string sku)
    {
        return new Product
        {
            Id = Guid.NewGuid(),
            Sku = sku,
            Name = name,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static WorkRate BuildWorkRate(string name, decimal? dailyWage)
    {
        WorkRate workRate = new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            IsActive = dailyWage.HasValue,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        if (dailyWage.HasValue)
        {
            workRate.Versions.Add(new WorkRateVersion
            {
                Id = Guid.NewGuid(),
                WorkRateId = workRate.Id,
                DailyWage = dailyWage.Value,
                ValidFrom = new DateOnly(2026, 1, 1),
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        return workRate;
    }

    private static ProductWorkRate BuildRate(
        Product product,
        WorkRate workRate,
        DateOnly validFrom,
        ProductWorkRateStatus status)
    {
        return new ProductWorkRate
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Product = product,
            WorkRateId = workRate.Id,
            WorkRate = workRate,
            AssemblyRatePerDay = 8,
            ValidFrom = validFrom,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
