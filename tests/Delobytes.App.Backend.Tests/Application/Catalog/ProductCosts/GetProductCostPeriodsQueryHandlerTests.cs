using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Tests.Infrastructure;
using FluentAssertions;
using FluentAssertions.Specialized;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.ProductCosts;

public class GetProductCostPeriodsQueryHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();

    // Deliberately not the UTC date: the history is cut at the tenant calendar date.
    private static readonly DateOnly TenantToday = new DateOnly(2026, 5, 14);

    private readonly Mock<IProductRepository> _productRepositoryMock;
    private readonly Mock<IProductDirectCostRepository> _directCostRepositoryMock;
    private readonly Mock<IBomLineRepository> _bomLineRepositoryMock;
    private readonly Mock<IProductWorkRateRepository> _productWorkRateRepositoryMock;
    private readonly Mock<IProductCostSnapshotRepository> _snapshotRepositoryMock;
    private readonly Mock<ICostCalculator> _costCalculatorMock;
    private readonly GetProductCostPeriodsQueryHandler _handler;

    public GetProductCostPeriodsQueryHandlerTests()
    {
        _productRepositoryMock = new Mock<IProductRepository>();
        _directCostRepositoryMock = new Mock<IProductDirectCostRepository>();
        _bomLineRepositoryMock = new Mock<IBomLineRepository>();
        _productWorkRateRepositoryMock = new Mock<IProductWorkRateRepository>();
        _snapshotRepositoryMock = new Mock<IProductCostSnapshotRepository>();
        _costCalculatorMock = new Mock<ICostCalculator>();

        _bomLineRepositoryMock
            .Setup(repository => repository.GetHistoryByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<BomLine>());

        _directCostRepositoryMock
            .Setup(repository => repository.GetHistoryByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ProductDirectCost>());

        _productWorkRateRepositoryMock
            .Setup(repository => repository.GetByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ProductWorkRate>());

        _snapshotRepositoryMock
            .Setup(repository => repository.GetHistoryAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((0, (IReadOnlyList<ProductCostSnapshot>)Array.Empty<ProductCostSnapshot>()));

        _handler = new GetProductCostPeriodsQueryHandler(
            _productRepositoryMock.Object,
            _directCostRepositoryMock.Object,
            _bomLineRepositoryMock.Object,
            _productWorkRateRepositoryMock.Object,
            _snapshotRepositoryMock.Object,
            _costCalculatorMock.Object,
            TenantTimeTestDoubles.TenantContext(TenantId).Object,
            TenantTimeTestDoubles.TenantTimeService(TenantId, TenantToday).Object);
    }

    [Fact]
    public async Task Handle_UnknownProduct_ThrowsAndDoesNotCalculate()
    {
        Func<Task> action = () => _handler.Handle(Query(Guid.NewGuid()), CancellationToken.None);

        ExceptionAssertions<AppException> exception = await action.Should().ThrowAsync<AppException>();

        exception.Which.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
        _costCalculatorMock.Verify(
            calculator => calculator.CalculateAsync(
                It.IsAny<Guid>(),
                It.IsAny<DateOnly>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_RecalculatesOnEveryChangeDateAndCollapsesEqualCosts()
    {
        Guid productId = Guid.NewGuid();
        SetupProduct(productId);

        // Two figure versions, one composition version and one recorded change day.
        SetupFigureVersions(Version(productId, new DateOnly(2026, 2, 1)), Version(productId, new DateOnly(2026, 4, 1)));
        SetupComposition(new DateOnly(2026, 3, 1));
        SetupSnapshots(new DateOnly(2026, 4, 20));

        SetupCost((date) => date < new DateOnly(2026, 3, 1) ? 219m : 229m);

        GetProductCostPeriodsResponse response = await _handler.Handle(Query(productId), CancellationToken.None);

        // Today is always a candidate, so the period in force is reported even without a new version.
        List<DateOnly> calculated = _costCalculatorMock.Invocations
            .Where(invocation => invocation.Method.Name == nameof(ICostCalculator.CalculateAsync))
            .Select(invocation => (DateOnly)invocation.Arguments[1])
            .ToList();

        calculated.Should().Equal(
            new DateOnly(2026, 2, 1),
            new DateOnly(2026, 3, 1),
            new DateOnly(2026, 4, 1),
            new DateOnly(2026, 4, 20),
            TenantToday);

        response.Items.Should().HaveCount(2);
        response.Items[0].ValidFrom.Should().Be(new DateOnly(2026, 2, 1));
        response.Items[0].ValidTo.Should().Be(new DateOnly(2026, 3, 1));
        response.Items[0].TotalCost.Should().Be(219m);
        response.Items[1].ValidFrom.Should().Be(new DateOnly(2026, 3, 1));
        response.Items[1].ValidTo.Should().BeNull();
        response.Items[1].TotalCost.Should().Be(229m);
    }

    [Fact]
    public async Task Handle_IgnoresDatesAfterToday()
    {
        Guid productId = Guid.NewGuid();
        SetupProduct(productId);

        SetupFigureVersions(Version(productId, new DateOnly(2026, 2, 1)), Version(productId, new DateOnly(2026, 6, 1)));
        SetupCost(_ => 100m);

        await _handler.Handle(Query(productId), CancellationToken.None);

        List<DateOnly> calculated = _costCalculatorMock.Invocations
            .Where(invocation => invocation.Method.Name == nameof(ICostCalculator.CalculateAsync))
            .Select(invocation => (DateOnly)invocation.Arguments[1])
            .ToList();

        calculated.Should().Equal(new DateOnly(2026, 2, 1), TenantToday);
    }

    [Fact]
    public async Task Handle_CallsCalculatorOnceForADateSharedBySeveralSources()
    {
        Guid productId = Guid.NewGuid();
        SetupProduct(productId);

        // Yesterday's basis switch: figure version, snapshot and composition closure share the date.
        DateOnly shared = new DateOnly(2026, 5, 13);
        SetupFigureVersions(Version(productId, shared));
        SetupComposition(shared);
        SetupSnapshots(shared);
        SetupCost(_ => 232m);

        await _handler.Handle(Query(productId), CancellationToken.None);

        _costCalculatorMock.Invocations
            .Count(invocation => invocation.Method.Name == nameof(ICostCalculator.CalculateAsync))
            .Should().Be(2);
    }

    [Fact]
    public async Task Handle_ReportsBasisAndCompletenessOfEachPeriod()
    {
        Guid productId = Guid.NewGuid();
        SetupProduct(productId);

        // Composition before the switch, figure from 1 May.
        SetupComposition(new DateOnly(2026, 2, 1));
        SetupFigureVersions(Version(productId, new DateOnly(2026, 5, 1)));
        SetupCost(date => date < new DateOnly(2026, 5, 1)
            ? 219m
            : 232m, directFrom: new DateOnly(2026, 5, 1));

        GetProductCostPeriodsResponse response = await _handler.Handle(Query(productId), CancellationToken.None);

        response.Items.Should().HaveCount(2);
        response.Items[0].Basis.Should().Be(CostBasis.Components);
        response.Items[1].Basis.Should().Be(CostBasis.DirectCost);
    }

    private static GetProductCostPeriodsQuery Query(Guid productId)
    {
        return new GetProductCostPeriodsQuery { ProductId = productId };
    }

    private void SetupProduct(Guid productId)
    {
        _productRepositoryMock
            .Setup(repository => repository.GetByIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Product { Id = productId, Code = "P-1", Sku = "SKU-1", Name = "Товар" });
    }

    private void SetupFigureVersions(params ProductDirectCost[] versions)
    {
        _directCostRepositoryMock
            .Setup(repository => repository.GetHistoryByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(versions);
    }

    private void SetupComposition(DateOnly validFrom)
    {
        _bomLineRepositoryMock
            .Setup(repository => repository.GetHistoryByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new BomLine
                {
                    Id = Guid.NewGuid(),
                    ProductId = Guid.Empty,
                    ComponentId = Guid.NewGuid(),
                    Quantity = 1m,
                    ValidFrom = validFrom,
                    CreatedAt = DateTimeOffset.UtcNow,
                },
            });
    }

    private void SetupSnapshots(params DateOnly[] dates)
    {
        IReadOnlyList<ProductCostSnapshot> snapshots = dates
            .Select(date => new ProductCostSnapshot
            {
                Id = Guid.NewGuid(),
                ProductId = Guid.Empty,
                AsOfDate = date,
                TriggerReason = "BomChanged",
                LinesSnapshotJson = "[]",
                CalculatedAt = DateTimeOffset.UtcNow,
            })
            .ToList();

        _snapshotRepositoryMock
            .Setup(repository => repository.GetHistoryAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((snapshots.Count, snapshots));
    }

    /// <summary>
    /// Cost stub: amounts before <paramref name="directFrom"/> come from the composition, from that
    /// date onwards from the single figure, mirroring what the calculator does for both bases.
    /// </summary>
    private void SetupCost(Func<DateOnly, decimal> total, DateOnly? directFrom = null)
    {
        _costCalculatorMock
            .Setup(calculator => calculator.CalculateAsync(It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid productId, DateOnly date, CancellationToken _) =>
            {
                bool isDirect = directFrom.HasValue && date >= directFrom.Value;
                decimal amount = total(date);

                return new CostBreakdown(
                    productId,
                    date,
                    MaterialCost: isDirect ? 0m : amount,
                    LogisticsCost: 0m,
                    PackagingCost: 0m,
                    LaborCost: 0m,
                    TotalCost: amount,
                    Lines: Array.Empty<CostLine>(),
                    Warnings: Array.Empty<CostWarning>(),
                    Basis: isDirect ? CostBasis.DirectCost : CostBasis.Components,
                    DirectCost: isDirect ? amount : 0m);
            });
    }

    private static ProductDirectCost Version(Guid productId, DateOnly validFrom)
    {
        return new ProductDirectCost
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            AmountPerUnit = 219m,
            ValidFrom = validFrom,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
