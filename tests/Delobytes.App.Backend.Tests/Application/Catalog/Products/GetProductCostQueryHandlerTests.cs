// GetProductCostQueryHandlerTests.cs

using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Calculation;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Tests.Infrastructure;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Products;

/// <summary>
/// Tests for GetProductCostQueryHandler.
/// Validates the query handler correctly invokes ICostCalculator and maps the breakdown to response DTO.
/// </summary>
public class GetProductCostQueryHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();

    // Deliberately not the UTC date: a tenant east of UTC must be priced against its own calendar day.
    private static readonly DateOnly TenantToday = new DateOnly(2026, 11, 9);

    private readonly Mock<IProductRepository> _productRepositoryMock;
    private readonly Mock<ICostCalculator> _costCalculatorMock;
    private readonly Mock<ITenantTimeService> _tenantTimeServiceMock;
    private readonly GetProductCostQueryHandler _handler;

    public GetProductCostQueryHandlerTests()
    {
        _productRepositoryMock = new Mock<IProductRepository>();
        _costCalculatorMock = new Mock<ICostCalculator>();
        _tenantTimeServiceMock = TenantTimeTestDoubles.TenantTimeService(TenantToday);

        _handler = new GetProductCostQueryHandler(
            _productRepositoryMock.Object,
            _costCalculatorMock.Object,
            _tenantTimeServiceMock.Object);
    }

    [Fact]
    public async Task Handle_ExistingProduct_ReturnsCompleteBreakdown()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        Guid productWorkRateId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();
        Guid workRateVersionId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        CostBreakdown breakdown = new CostBreakdown(
            ProductId: productId,
            AsOfDate: asOf,
            MaterialCost: 100m,
            LogisticsCost: 50m,
            PackagingCost: 20m,
            LaborCost: 30m,
            TotalCost: 200m,
            Lines: new List<CostLine>
            {
                new CostLine(Guid.NewGuid(), "Ткань", ComponentCategory.Material, 2m, 50m, 100m),
                new CostLine(Guid.NewGuid(), "Доставка", ComponentCategory.Logistics, 1m, 50m, 50m),
            },
            Warnings: new List<CostWarning>(),
            ProductWorkRateId: productWorkRateId,
            WorkRateId: workRateId,
            WorkRateVersionId: workRateVersionId);

        _productRepositoryMock
            .Setup(repository => repository.ExistsAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateAsync(productId, asOf, It.IsAny<CancellationToken>()))
            .ReturnsAsync(breakdown);

        GetProductCostQuery query = new GetProductCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
        };

        // Act
        GetProductCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.ProductId.Should().Be(productId);
        response.AsOfDate.Should().Be(asOf);
        response.MaterialCost.Should().Be(100m);
        response.LogisticsCost.Should().Be(50m);
        response.PackagingCost.Should().Be(20m);
        response.LaborCost.Should().Be(30m);
        response.ProductWorkRateId.Should().Be(productWorkRateId);
        response.WorkRateId.Should().Be(workRateId);
        response.WorkRateVersionId.Should().Be(workRateVersionId);
        response.TotalCost.Should().Be(200m);
        response.IsComplete.Should().BeTrue();
        response.Lines.Should().HaveCount(2);
        response.Warnings.Should().BeEmpty();

        _productRepositoryMock.Verify(
            repository => repository.ExistsAsync(productId, It.IsAny<CancellationToken>()),
            Times.Once);

        _costCalculatorMock.Verify(
            calculator => calculator.CalculateAsync(productId, asOf, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ProductNotFound_ReturnsFoundFalse()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        _productRepositoryMock
            .Setup(repository => repository.ExistsAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        GetProductCostQuery query = new GetProductCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
        };

        // Act
        Func<Task> act = () => _handler.Handle(query, CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);

        _costCalculatorMock.Verify(
            calculator => calculator.CalculateAsync(It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_NullAsOf_UsesTenantTodayForCalculation()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly today = TenantToday;

        CostBreakdown breakdown = new CostBreakdown(
            ProductId: productId,
            AsOfDate: today,
            MaterialCost: 150m,
            LogisticsCost: 0m,
            PackagingCost: 0m,
            LaborCost: 50m,
            TotalCost: 200m,
            Lines: new List<CostLine>(),
            Warnings: new List<CostWarning>());

        _productRepositoryMock
            .Setup(repository => repository.ExistsAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateAsync(productId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(breakdown);

        GetProductCostQuery query = new GetProductCostQuery
        {
            ProductId = productId,
            AsOf = null,
        };

        // Act
        GetProductCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.AsOfDate.Should().Be(today);

        _costCalculatorMock.Verify(
            calculator => calculator.CalculateAsync(productId, today, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_IncompleteBreakdown_ReturnsWarnings()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        Guid componentId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        CostWarning warning = new CostWarning(
            CostWarningReason.ComponentPriceMissing,
            componentId,
            "Фурнитура",
            AsOfDate: asOf);

        CostBreakdown breakdown = new CostBreakdown(
            ProductId: productId,
            AsOfDate: asOf,
            MaterialCost: 100m,
            LogisticsCost: 0m,
            PackagingCost: 0m,
            LaborCost: 0m,
            TotalCost: 100m,
            Lines: new List<CostLine>
            {
                new CostLine(Guid.NewGuid(), "Ткань", ComponentCategory.Material, 2m, 50m, 100m),
                new CostLine(componentId, "Фурнитура", ComponentCategory.Material, 3m, 0m, 0m),
            },
            Warnings: new List<CostWarning> { warning });

        _productRepositoryMock
            .Setup(repository => repository.ExistsAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateAsync(productId, asOf, It.IsAny<CancellationToken>()))
            .ReturnsAsync(breakdown);

        GetProductCostQuery query = new GetProductCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
        };

        // Act
        GetProductCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.IsComplete.Should().BeFalse();
        response.Lines.Should().HaveCount(2);
        response.Warnings.Should().HaveCount(1);
        response.Warnings[0].Type.Should().Be("MissingComponentPrice");
        response.Warnings[0].ComponentId.Should().Be(componentId);
    }

    [Fact]
    public async Task Handle_MapsAllCostLineProperties()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        Guid componentId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        CostLine line = new CostLine(
            ComponentId: componentId,
            ComponentName: "Коробка",
            Category: ComponentCategory.Packaging,
            Quantity: 5m,
            PricePerUnit: 10.5m,
            LineTotal: 52.5m);

        CostBreakdown breakdown = new CostBreakdown(
            ProductId: productId,
            AsOfDate: asOf,
            MaterialCost: 0m,
            LogisticsCost: 0m,
            PackagingCost: 52.5m,
            LaborCost: 0m,
            TotalCost: 52.5m,
            Lines: new List<CostLine> { line },
            Warnings: new List<CostWarning>());

        _productRepositoryMock
            .Setup(repository => repository.ExistsAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateAsync(productId, asOf, It.IsAny<CancellationToken>()))
            .ReturnsAsync(breakdown);

        GetProductCostQuery query = new GetProductCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
        };

        // Act
        GetProductCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.Lines.Should().HaveCount(1);
        GetProductCostLineDto responseLineDto = response.Lines[0];
        responseLineDto.ComponentId.Should().Be(componentId);
        responseLineDto.ComponentName.Should().Be("Коробка");
        responseLineDto.Category.Should().Be(ComponentCategory.Packaging);
        responseLineDto.Quantity.Should().Be(5m);
        responseLineDto.PricePerUnit.Should().Be(10.5m);
        responseLineDto.LineTotal.Should().Be(52.5m);
    }
}
