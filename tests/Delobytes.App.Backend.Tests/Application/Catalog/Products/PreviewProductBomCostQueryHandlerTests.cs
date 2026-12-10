// PreviewProductBomCostQueryHandlerTests.cs

using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Accounting;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Tests.Infrastructure;
using FluentAssertions;
using FluentAssertions.Specialized;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.Products;

/// <summary>
/// Tests for PreviewProductBomCostQueryHandler.
/// Validates that a draft is priced in one component lookup and that the response carries the
/// persisted composition as a baseline together with the signed difference between the two.
/// </summary>
public class PreviewProductBomCostQueryHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();

    private static readonly DateOnly TenantToday = new DateOnly(2026, 11, 9);

    private readonly Mock<IProductRepository> _productRepositoryMock;
    private readonly Mock<IComponentRepository> _componentRepositoryMock;
    private readonly Mock<IProductDirectCostRepository> _directCostRepositoryMock;
    private readonly Mock<IBomLineRepository> _bomLineRepositoryMock;
    private readonly Mock<ICostCalculator> _costCalculatorMock;
    private readonly Mock<ITenantContext> _tenantContextMock;
    private readonly Mock<ITenantTimeService> _tenantTimeServiceMock;
    private readonly PreviewProductBomCostQueryHandler _handler;

    public PreviewProductBomCostQueryHandlerTests()
    {
        _productRepositoryMock = new Mock<IProductRepository>();
        _componentRepositoryMock = new Mock<IComponentRepository>();
        _directCostRepositoryMock = new Mock<IProductDirectCostRepository>();
        _bomLineRepositoryMock = new Mock<IBomLineRepository>();
        _costCalculatorMock = new Mock<ICostCalculator>();
        _tenantContextMock = TenantTimeTestDoubles.TenantContext(TenantId);
        _tenantTimeServiceMock = TenantTimeTestDoubles.TenantTimeService(TenantId, TenantToday);

        _handler = new PreviewProductBomCostQueryHandler(
            _productRepositoryMock.Object,
            _componentRepositoryMock.Object,
            _directCostRepositoryMock.Object,
            _bomLineRepositoryMock.Object,
            _costCalculatorMock.Object,
            _tenantContextMock.Object,
            _tenantTimeServiceMock.Object);
    }

    [Fact]
    public async Task Handle_DraftDiffersFromPersistedComposition_ReturnsSignedDelta()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        Component material = BuildComponent("Ткань", ComponentCategory.Material);
        Component logistics = BuildComponent("Доставка", ComponentCategory.Logistics);

        // Draft: material went up, labour stayed put, because labour is not derived from the composition.
        CostBreakdown previewBreakdown = BuildBreakdown(
            productId,
            asOf,
            materialCost: 130m,
            logisticsCost: 50m,
            packagingCost: 20m,
            laborCost: 30m,
            isComplete: true);

        // Persisted: the composition the editor was opened with.
        CostBreakdown baselineBreakdown = BuildBreakdown(
            productId,
            asOf,
            materialCost: 100m,
            logisticsCost: 60m,
            packagingCost: 20m,
            laborCost: 30m,
            isComplete: true);

        SetupProductAndComponents(productId, asOf, new[] { material, logistics }, previewBreakdown, baselineBreakdown);

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = material.Id, Quantity = 2m },
                new PreviewProductBomCostLine { ComponentId = logistics.Id, Quantity = 1m },
            },
        };

        // Act
        PreviewProductBomCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.Preview.Should().NotBeNull();
        response.Preview!.TotalCost.Should().Be(230m);

        response.Delta.Should().NotBeNull();
        response.Delta!.MaterialDelta.Should().Be(30m);
        response.Delta.LogisticsDelta.Should().Be(-10m);
        response.Delta.PackagingDelta.Should().Be(0m);
        response.Delta.LaborDelta.Should().Be(0m);
        response.Delta.TotalDelta.Should().Be(20m);
        response.Delta.TotalDelta.Should().Be(response.Preview.TotalCost - response.Baseline!.TotalCost);

        // Both sides are priced from one request, so the baseline must have been asked for exactly once.
        _costCalculatorMock.Verify(
            calculator => calculator.CalculateAsync(productId, asOf, It.IsAny<CancellationToken>()),
            Times.Once);
        _costCalculatorMock.Verify(
            calculator => calculator.CalculateForLinesAsync(
                productId,
                asOf,
                It.IsAny<IReadOnlyList<CostCalculationLine>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_BaselineMirrorsPersistedCostAndCarriesNoLines()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        Component material = BuildComponent("Ткань", ComponentCategory.Material);

        CostBreakdown previewBreakdown = BuildBreakdown(productId, asOf, 100m, 0m, 0m, 30m, isComplete: true);
        CostBreakdown baselineBreakdown = BuildBreakdown(productId, asOf, 100m, 50m, 20m, 30m, isComplete: false);

        SetupProductAndComponents(productId, asOf, new[] { material }, previewBreakdown, baselineBreakdown);

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = material.Id, Quantity = 2m },
            },
        };

        // Act
        PreviewProductBomCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.Baseline.Should().NotBeNull();
        response.Baseline!.MaterialCost.Should().Be(100m);
        response.Baseline.LogisticsCost.Should().Be(50m);
        response.Baseline.PackagingCost.Should().Be(20m);
        response.Baseline.LaborCost.Should().Be(30m);
        response.Baseline.TotalCost.Should().Be(200m);
        response.Baseline.IsComplete.Should().BeFalse();

        // The baseline type has no Lines member at all: assert that so a future refactor that adds one
        // cannot silently start shipping the whole composition on every keystroke.
        typeof(PreviewProductBomCostBaseline)
            .GetProperty("Lines")
            .Should()
            .BeNull();
    }

    [Fact]
    public async Task Handle_QuantityChangedInDraft_ChangesMaterialDeltaAndLeavesLaborDeltaAtZero()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        Component material = BuildComponent("Ткань", ComponentCategory.Material);

        // The draft doubles the quantity of a component priced at 50 per unit.
        CostBreakdown previewBreakdown = BuildBreakdown(productId, asOf, 200m, 0m, 0m, 42m, isComplete: true);
        CostBreakdown baselineBreakdown = BuildBreakdown(productId, asOf, 100m, 0m, 0m, 42m, isComplete: true);

        SetupProductAndComponents(productId, asOf, new[] { material }, previewBreakdown, baselineBreakdown);

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = material.Id, Quantity = 4m },
            },
        };

        // Act
        PreviewProductBomCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.Delta!.MaterialDelta.Should().Be(100m);
        response.Delta.LaborDelta.Should().Be(0m);
        response.Delta.TotalDelta.Should().Be(100m);
    }

    [Fact]
    public async Task Handle_DraftWithDuplicateComponentIds_ThrowsValidationFailed()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        Guid componentId = Guid.NewGuid();

        SetupProduct(productId);

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = new DateOnly(2026, 3, 15),
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = componentId, Quantity = 1m },
                new PreviewProductBomCostLine { ComponentId = componentId, Quantity = 2m },
            },
        };

        // Act
        Func<Task> act = async () => await _handler.Handle(query, CancellationToken.None);

        // Assert
        ExceptionAssertions<AppException> exception =
            await act.Should().ThrowAsync<AppException>();

        exception.Which.Code.Should().Be(ErrorCodes.Common.ValidationFailed);

        _componentRepositoryMock.Verify(
            repository => repository.GetByIdsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_DraftWithNonPositiveQuantity_ThrowsInvalidQuantity()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        Guid componentId = Guid.NewGuid();

        SetupProduct(productId);

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = new DateOnly(2026, 3, 15),
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = componentId, Quantity = 0m },
            },
        };

        // Act
        Func<Task> act = async () => await _handler.Handle(query, CancellationToken.None);

        // Assert
        ExceptionAssertions<AppException> exception =
            await act.Should().ThrowAsync<AppException>();

        exception.Which.Code.Should().Be(CatalogErrorCodes.BomLineInvalidQuantity);
    }

    [Fact]
    public async Task Handle_UnknownComponentId_ThrowsComponentNotFound()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);
        Guid knownComponentId = Guid.NewGuid();
        Guid unknownComponentId = Guid.NewGuid();

        Component knownComponent = BuildComponent("Ткань", ComponentCategory.Material);
        knownComponent.Id = knownComponentId;

        SetupProduct(productId);

        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Component> { knownComponent });

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = knownComponentId, Quantity = 1m },
                new PreviewProductBomCostLine { ComponentId = unknownComponentId, Quantity = 1m },
            },
        };

        // Act
        Func<Task> act = async () => await _handler.Handle(query, CancellationToken.None);

        // Assert
        ExceptionAssertions<AppException> exception =
            await act.Should().ThrowAsync<AppException>();

        exception.Which.Code.Should().Be(CatalogErrorCodes.BomComponentNotFound);

        _costCalculatorMock.Verify(
            calculator => calculator.CalculateForLinesAsync(
                It.IsAny<Guid>(),
                It.IsAny<DateOnly>(),
                It.IsAny<IReadOnlyList<CostCalculationLine>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_ArchivedComponentInDraft_ThrowsComponentArchived()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        Component archived = BuildComponent("Архивный", ComponentCategory.Material);
        archived.IsActive = false;

        SetupProduct(productId);

        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Component> { archived });

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = archived.Id, Quantity = 1m },
            },
        };

        // Act
        Func<Task> act = async () => await _handler.Handle(query, CancellationToken.None);

        // Assert
        ExceptionAssertions<AppException> exception =
            await act.Should().ThrowAsync<AppException>();

        // The draft is refused exactly like the save would refuse it, so the preview never prices a
        // composition the user is not allowed to store.
        exception.Which.Code.Should().Be(CatalogErrorCodes.BomComponentArchived);

        _costCalculatorMock.Verify(
            calculator => calculator.CalculateForLinesAsync(
                It.IsAny<Guid>(),
                It.IsAny<DateOnly>(),
                It.IsAny<IReadOnlyList<CostCalculationLine>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_EmptyDraft_ReturnsMissingBomWarningInsteadOfFailing()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        CostWarning missingBomWarning = new CostWarning(
            CostWarningType.MissingBom,
            "Состав товара не определён на дату 2026-03-15.",
            null);

        // An empty draft is valid input: it means "no composition", so labour is still reported on its own.
        CostBreakdown previewBreakdown = new CostBreakdown(
            ProductId: productId,
            AsOfDate: asOf,
            MaterialCost: 0m,
            LogisticsCost: 0m,
            PackagingCost: 0m,
            LaborCost: 30m,
            TotalCost: 30m,
            Lines: new List<CostLine>(),
            Warnings: new List<CostWarning> { missingBomWarning });

        CostBreakdown baselineBreakdown = BuildBreakdown(productId, asOf, 100m, 0m, 0m, 30m, isComplete: true);

        SetupProduct(productId);

        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Component>());

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateForLinesAsync(
                productId,
                asOf,
                It.IsAny<IReadOnlyList<CostCalculationLine>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(previewBreakdown);

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateAsync(productId, asOf, It.IsAny<CancellationToken>()))
            .ReturnsAsync(baselineBreakdown);

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Lines = new List<PreviewProductBomCostLine>(),
        };

        // Act
        PreviewProductBomCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.Preview.Should().NotBeNull();
        response.Preview!.IsComplete.Should().BeFalse();
        response.Preview.Warnings.Should().ContainSingle();
        response.Preview.Warnings[0].Type.Should().Be(nameof(CostWarningType.MissingBom));
        response.Preview.LaborCost.Should().Be(30m);

        // The draft drops the only priced positions, so the material bucket loses all of it.
        // Labour is charged whether or not a composition exists, so it cancels out of the difference.
        response.Delta!.MaterialDelta.Should().Be(-100m);
        response.Delta.LaborDelta.Should().Be(0m);
        response.Delta.TotalDelta.Should().Be(-100m);

        _componentRepositoryMock.Verify(
            repository => repository.GetByIdsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_ProductNotFound_ReturnsFoundFalseWithoutCalculating()
    {
        // Arrange
        Guid productId = Guid.NewGuid();

        _productRepositoryMock
            .Setup(repository => repository.ExistsAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = new DateOnly(2026, 3, 15),
            Lines = new List<PreviewProductBomCostLine>(),
        };

        // Act
        Func<Task> act = () => _handler.Handle(query, CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
    }

    [Fact]
    public async Task Handle_NullAsOf_UsesTodayForBothSides()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly today = TenantToday;
        Guid componentId = Guid.NewGuid();

        Component component = BuildComponent("Ткань", ComponentCategory.Material);
        component.Id = componentId;

        SetupProduct(productId);

        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Component> { component });

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateForLinesAsync(
                productId,
                today,
                It.IsAny<IReadOnlyList<CostCalculationLine>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildBreakdown(productId, today, 100m, 0m, 0m, 30m, isComplete: true));

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateAsync(productId, today, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildBreakdown(productId, today, 40m, 0m, 0m, 30m, isComplete: true));

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = componentId, Quantity = 2m },
            },
        };

        // Act
        PreviewProductBomCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.Preview!.AsOfDate.Should().Be(today);
        response.Delta!.MaterialDelta.Should().Be(60m);
    }

    [Fact]
    public async Task Handle_MultipleLines_LoadsComponentsInOneBatchAndKeepsDraftOrder()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);
        Guid firstId = Guid.NewGuid();
        Guid secondId = Guid.NewGuid();
        Guid thirdId = Guid.NewGuid();

        Component first = BuildComponent("Первая", ComponentCategory.Material);
        first.Id = firstId;
        Component second = BuildComponent("Вторая", ComponentCategory.Logistics);
        second.Id = secondId;
        Component third = BuildComponent("Третья", ComponentCategory.Packaging);
        third.Id = thirdId;

        IReadOnlyList<Guid>? requestedIds = null;

        SetupProduct(productId);

        // The repository is free to answer in any order; the handler must not rely on it.
        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<Guid>, CancellationToken>((ids, _) => requestedIds = ids)
            .ReturnsAsync(new List<Component> { third, first, second });

        List<CostCalculationLine>? calculatorLines = null;

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateForLinesAsync(
                productId,
                asOf,
                It.IsAny<IReadOnlyList<CostCalculationLine>>(),
                It.IsAny<CancellationToken>()))
            .Callback<Guid, DateOnly, IReadOnlyList<CostCalculationLine>, CancellationToken>(
                (_, _, lines, _) => calculatorLines = lines.ToList())
            .ReturnsAsync(BuildBreakdown(productId, asOf, 10m, 0m, 0m, 0m, isComplete: true));

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateAsync(productId, asOf, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildBreakdown(productId, asOf, 0m, 0m, 0m, 0m, isComplete: true));

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = firstId, Quantity = 1m },
                new PreviewProductBomCostLine { ComponentId = secondId, Quantity = 2m },
                new PreviewProductBomCostLine { ComponentId = thirdId, Quantity = 3m },
            },
        };

        // Act
        await _handler.Handle(query, CancellationToken.None);

        // Assert
        requestedIds.Should().NotBeNull();
        requestedIds.Should().Equal(firstId, secondId, thirdId);

        _componentRepositoryMock.Verify(
            repository => repository.GetByIdsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()),
            Times.Once);

        calculatorLines.Should().NotBeNull();
        calculatorLines!.Select(line => line.ComponentId).Should().Equal(firstId, secondId, thirdId);
        calculatorLines!.Select(line => line.Quantity).Should().Equal(1m, 2m, 3m);
    }

    [Fact]
    public async Task Handle_DraftWithMixedQuantities_ProducesBucketDeltasThatDoNotCancelOut()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);
        Guid materialId = Guid.NewGuid();
        Guid logisticsId = Guid.NewGuid();

        Component material = BuildComponent("Ткань", ComponentCategory.Material);
        material.Id = materialId;
        Component logistics = BuildComponent("Доставка", ComponentCategory.Logistics);
        logistics.Id = logisticsId;

        // A material line for 200 is dropped and a logistics line for 200 appears: the total is unchanged,
        // so only the category-level deltas can tell the user the composition actually moved.
        CostBreakdown previewBreakdown = BuildBreakdown(productId, asOf, 0m, 200m, 0m, 30m, isComplete: true);
        CostBreakdown baselineBreakdown = BuildBreakdown(productId, asOf, 200m, 0m, 0m, 30m, isComplete: true);

        SetupProductAndComponents(productId, asOf, new[] { material, logistics }, previewBreakdown, baselineBreakdown);

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = logisticsId, Quantity = 4m },
            },
        };

        // Act
        PreviewProductBomCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.Delta!.TotalDelta.Should().Be(0m);
        response.Delta.MaterialDelta.Should().Be(-200m);
        response.Delta.LogisticsDelta.Should().Be(200m);
    }

    private void SetupProduct(Guid productId)
    {
        _productRepositoryMock
            .Setup(repository => repository.ExistsAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    [Fact]
    public async Task Handle_DirectCostInForceOnAsOfDate_RejectsPreviewExplicitly()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        SetupProduct(productId);

        _directCostRepositoryMock
            .Setup(repository => repository.GetEffectiveAtAsync(
                productId,
                asOf,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProductDirectCost
            {
                Id = Guid.NewGuid(),
                ProductId = productId,
                AmountPerUnit = 900m,
                ValidFrom = new DateOnly(2026, 1, 1),
            });

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Lines = new List<PreviewProductBomCostLine>(),
        };

        // Act
        Func<Task> action = () => _handler.Handle(query, CancellationToken.None);

        // Assert: the draft prices a basis the product does not use, so no comparison is produced.
        ExceptionAssertions<AppException> exception = await action.Should().ThrowAsync<AppException>();

        exception.Which.Code.Should().Be(CatalogErrorCodes.ProductCostBasisPreviewUnsupported);

        _costCalculatorMock.Verify(
            calculator => calculator.CalculateForLinesAsync(
                It.IsAny<Guid>(),
                It.IsAny<DateOnly>(),
                It.IsAny<IReadOnlyList<CostCalculationLine>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_DirectCostInForceButCompositionBasisRequested_PricesDraftAgainstTheComposition()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        Component material = BuildComponent("Ткань", ComponentCategory.Material);

        // The user switched the basis to the composition but has not saved the switch yet, so the
        // figure is still what the product is billed by. The draft must still be priced: otherwise
        // the editor would refuse every keystroke until the switch is written.
        CostBreakdown previewBreakdown = BuildBreakdown(productId, asOf, 260m, 0m, 0m, 0m, isComplete: true);

        // The composition was closed on the switch date, so the baseline is labour alone: the figure
        // must not leak into "было", otherwise the total would add the old 900 to the new lines.
        CostBreakdown compositionBaseline = BuildBreakdown(productId, asOf, 0m, 0m, 0m, 40m, isComplete: false);

        SetupProductAndComponents(productId, asOf, new[] { material }, previewBreakdown, compositionBaseline);

        // The handler prices the stored composition with an empty line list, so that call returns the
        // labour-only baseline instead of the draft breakdown.
        _costCalculatorMock
            .Setup(calculator => calculator.CalculateForLinesAsync(
                productId,
                asOf,
                It.Is<IReadOnlyList<CostCalculationLine>>(lines => lines.Count == 0),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(compositionBaseline);

        _bomLineRepositoryMock
            .Setup(repository => repository.GetEffectiveAtAsync(productId, asOf, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BomLine>());

        _directCostRepositoryMock
            .Setup(repository => repository.GetEffectiveAtAsync(productId, asOf, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProductDirectCost
            {
                Id = Guid.NewGuid(),
                ProductId = productId,
                AmountPerUnit = 900m,
                ValidFrom = new DateOnly(2026, 1, 1),
            });

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Basis = CostBasis.Components,
            Lines = new List<PreviewProductBomCostLine>
            {
                new PreviewProductBomCostLine { ComponentId = material.Id, Quantity = 2m },
            },
        };

        // Act
        PreviewProductBomCostResponse response = await _handler.Handle(query, CancellationToken.None);

        // Assert
        response.Preview.Should().NotBeNull();
        response.Preview!.MaterialCost.Should().Be(260m);
        response.Preview.Basis.Should().Be(CostBasis.Components);

        response.Baseline!.TotalCost.Should().Be(40m);
        response.Delta!.TotalDelta.Should().Be(220m);

        // The figure is not read as the baseline at all.
        _costCalculatorMock.Verify(
            calculator => calculator.CalculateAsync(productId, asOf, It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_DirectCostInForceAndDirectCostBasisRequested_StillRejectsPreview()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        DateOnly asOf = new DateOnly(2026, 3, 15);

        SetupProduct(productId);

        _directCostRepositoryMock
            .Setup(repository => repository.GetEffectiveAtAsync(productId, asOf, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProductDirectCost
            {
                Id = Guid.NewGuid(),
                ProductId = productId,
                AmountPerUnit = 900m,
                ValidFrom = new DateOnly(2026, 1, 1),
            });

        PreviewProductBomCostQuery query = new PreviewProductBomCostQuery
        {
            ProductId = productId,
            AsOf = asOf,
            Basis = CostBasis.DirectCost,
            Lines = new List<PreviewProductBomCostLine>(),
        };

        // Act
        Func<Task> action = () => _handler.Handle(query, CancellationToken.None);

        // Assert
        ExceptionAssertions<AppException> exception = await action.Should().ThrowAsync<AppException>();

        exception.Which.Code.Should().Be(CatalogErrorCodes.ProductCostBasisPreviewUnsupported);
    }

    private void SetupProductAndComponents(
        Guid productId,
        DateOnly asOf,
        IReadOnlyList<Component> components,
        CostBreakdown previewBreakdown,
        CostBreakdown baselineBreakdown)
    {
        SetupProduct(productId);

        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(components);

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateForLinesAsync(
                productId,
                asOf,
                It.IsAny<IReadOnlyList<CostCalculationLine>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(previewBreakdown);

        _costCalculatorMock
            .Setup(calculator => calculator.CalculateAsync(productId, asOf, It.IsAny<CancellationToken>()))
            .ReturnsAsync(baselineBreakdown);
    }

    private static Component BuildComponent(string name, ComponentCategory category)
    {
        return new Component
        {
            Id = Guid.NewGuid(),
            Name = name,
            Unit = Unit.Piece,
            Category = category,
            IsActive = true,
        };
    }

    private static CostBreakdown BuildBreakdown(
        Guid productId,
        DateOnly asOf,
        decimal materialCost,
        decimal logisticsCost,
        decimal packagingCost,
        decimal laborCost,
        bool isComplete,
        decimal? directCost = null)
    {
        IReadOnlyList<CostWarning> warnings = isComplete
            ? new List<CostWarning>()
            : new List<CostWarning>
            {
                new CostWarning(CostWarningType.MissingComponentPrice, "Нет цены на компонент.", Guid.NewGuid()),
            };

        // In the single-figure basis the buckets stay zero and the figure is the total, exactly as
        // ProductCostCalculator builds it.
        decimal totalCost = directCost ?? materialCost + logisticsCost + packagingCost + laborCost;

        return new CostBreakdown(
            ProductId: productId,
            AsOfDate: asOf,
            MaterialCost: materialCost,
            LogisticsCost: logisticsCost,
            PackagingCost: packagingCost,
            LaborCost: laborCost,
            TotalCost: totalCost,
            Lines: new List<CostLine>(),
            Warnings: warnings,
            Basis: directCost is null ? CostBasis.Components : CostBasis.DirectCost,
            DirectCost: directCost ?? 0m);
    }
}
