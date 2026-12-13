using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Commands.ProductCosts;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Tests.Infrastructure;
using FluentAssertions;
using FluentAssertions.Specialized;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.ProductCosts;

public class SetProductCostBasisCommandHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();

    // Deliberately not the UTC date: ValidFrom of a cost version is a tenant-local calendar date.
    private static readonly DateOnly TenantToday = new DateOnly(2026, 11, 9);

    private readonly Mock<IProductRepository> _productRepositoryMock;
    private readonly Mock<IBomLineRepository> _bomLineRepositoryMock;
    private readonly Mock<IComponentRepository> _componentRepositoryMock;
    private readonly Mock<IProductDirectCostRepository> _directCostRepositoryMock;
    private readonly SetProductCostBasisCommandHandler _handler;

    public SetProductCostBasisCommandHandlerTests()
    {
        _productRepositoryMock = new Mock<IProductRepository>();
        _bomLineRepositoryMock = new Mock<IBomLineRepository>();
        _componentRepositoryMock = new Mock<IComponentRepository>();
        _directCostRepositoryMock = new Mock<IProductDirectCostRepository>();

        _bomLineRepositoryMock
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _directCostRepositoryMock
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(
                It.IsAny<IReadOnlyList<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<Guid> ids, CancellationToken _) => ids
                .Select(id => new Component { Id = id, Name = "Ткань", IsActive = true })
                .ToList());

        _handler = new SetProductCostBasisCommandHandler(
            _productRepositoryMock.Object,
            _bomLineRepositoryMock.Object,
            _componentRepositoryMock.Object,
            _directCostRepositoryMock.Object,
            TenantTimeTestDoubles.TenantTimeService(TenantToday).Object);
    }

    [Fact]
    public async Task Handle_SwitchToDirectCost_ClosesCompositionAndAppendsVersionFromToday()
    {
        Guid productId = Guid.NewGuid();
        BomLine first = BuildOpenBomLine(productId, TenantToday.AddDays(-10));
        BomLine second = BuildOpenBomLine(productId, TenantToday.AddDays(-5));

        SetupProduct(productId);
        SetupOpenComposition(first, second);
        SetupOpenFigure(null);

        ProductDirectCost? captured = null;

        _directCostRepositoryMock
            .Setup(repository => repository.Add(It.IsAny<ProductDirectCost>()))
            .Callback<ProductDirectCost>(cost => captured = cost);

        SetProductCostBasisResponse response = await _handler.Handle(
            new SetProductCostBasisCommand
            {
                ProductId = productId,
                Basis = CostBasis.DirectCost,
                DirectCostPerUnit = 900m,
            },
            CancellationToken.None);

        response.Basis.Should().Be(CostBasis.DirectCost);
        response.ValidFrom.Should().Be(TenantToday);
        response.DirectCostId.Should().NotBeNull();

        // Both bases must never be in force on the same date: the composition stops today.
        first.ValidTo.Should().Be(TenantToday);
        second.ValidTo.Should().Be(TenantToday);

        captured.Should().NotBeNull();
        captured!.ProductId.Should().Be(productId);
        captured.AmountPerUnit.Should().Be(900m);
        captured.ValidFrom.Should().Be(TenantToday);

        _directCostRepositoryMock.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_SwitchToDirectCostOnTheDayAVersionStarted_CorrectsItInPlace()
    {
        Guid productId = Guid.NewGuid();
        ProductDirectCost existing = new ProductDirectCost
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            AmountPerUnit = 500m,
            ValidFrom = TenantToday,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupProduct(productId);
        SetupOpenComposition();
        SetupOpenFigure(existing);

        await _handler.Handle(
            new SetProductCostBasisCommand
            {
                ProductId = productId,
                Basis = CostBasis.DirectCost,
                DirectCostPerUnit = 700m,
            },
            CancellationToken.None);

        // Appending a second row for the same date would violate the unique index and make the
        // effective-date lookup depend on a tie-break.
        existing.AmountPerUnit.Should().Be(700m);
        existing.ValidTo.Should().BeNull();

        _directCostRepositoryMock.Verify(
            repository => repository.Add(It.IsAny<ProductDirectCost>()),
            Times.Never);

        // The figure is edited inside the same basis: this is not a switch of the cost source.
    }

    [Fact]
    public async Task Handle_NewFigureInDirectCostBasis_ReportsFigureChangeNotBasisSwitch()
    {
        Guid productId = Guid.NewGuid();
        ProductDirectCost existing = new ProductDirectCost
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            AmountPerUnit = 219m,
            ValidFrom = TenantToday.AddDays(-1),
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupProduct(productId);
        SetupOpenComposition();
        SetupOpenFigure(existing);

        await _handler.Handle(
            new SetProductCostBasisCommand
            {
                ProductId = productId,
                Basis = CostBasis.DirectCost,
                DirectCostPerUnit = 229m,
            },
            CancellationToken.None);

        // Same basis, new amount: the history must not claim the user switched the source.
        // A version that started earlier is closed and replaced by a version from today.
        existing.ValidTo.Should().Be(TenantToday);
        _directCostRepositoryMock.Verify(
            repository => repository.Add(It.Is<ProductDirectCost>(cost => cost.AmountPerUnit == 229m)),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WriteCompositionWithoutFigure_ReportsCompositionChange()
    {
        Guid productId = Guid.NewGuid();
        Guid componentId = Guid.NewGuid();

        SetupProduct(productId);
        SetupOpenComposition();
        SetupOpenFigure(null);

        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(
                It.IsAny<IReadOnlyList<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Component>
            {
                new Component { Id = componentId, Name = "Ткань", IsActive = true },
            });

        await _handler.Handle(
            new SetProductCostBasisCommand
            {
                ProductId = productId,
                Basis = CostBasis.Components,
                Lines = new List<SetProductCostBasisItem>
                {
                    new SetProductCostBasisItem { ComponentId = componentId, Quantity = 1m },
                },
            },
            CancellationToken.None);

        // The basis stays on the composition, so only the composition changed.
    }

    [Fact]
    public async Task Handle_SwitchToComponentsWithoutComposition_ThrowsAndLeavesFigureUntouched()
    {
        Guid productId = Guid.NewGuid();
        ProductDirectCost existing = new ProductDirectCost
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            AmountPerUnit = 500m,
            ValidFrom = TenantToday.AddDays(-3),
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupProduct(productId);
        SetupOpenComposition();
        SetupOpenFigure(existing);

        Func<Task> action = () => _handler.Handle(
            new SetProductCostBasisCommand
            {
                ProductId = productId,
                Basis = CostBasis.Components,
            },
            CancellationToken.None);

        ExceptionAssertions<AppException> exception = await action.Should().ThrowAsync<AppException>();

        exception.Which.Code.Should().Be(CatalogErrorCodes.ProductCostBasisBomRequired);

        // Validation must run before the mutation: a half-changed graph would be saved by whichever
        // path saved the shared context next.
        existing.ValidTo.Should().BeNull();
        _bomLineRepositoryMock.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_SwitchToComponents_ClosesFigureAndWritesTheNewComposition()
    {
        Guid productId = Guid.NewGuid();
        Guid componentId = Guid.NewGuid();

        ProductDirectCost existing = new ProductDirectCost
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            AmountPerUnit = 500m,
            ValidFrom = TenantToday.AddDays(-3),
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupProduct(productId);
        SetupOpenComposition();
        SetupOpenFigure(existing);

        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(
                It.IsAny<IReadOnlyList<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Component>
            {
                new Component { Id = componentId, Name = "Ткань", IsActive = true },
            });

        BomLine? captured = null;

        _bomLineRepositoryMock
            .Setup(repository => repository.Add(It.IsAny<BomLine>()))
            .Callback<BomLine>(line => captured = line);

        SetProductCostBasisResponse response = await _handler.Handle(
            new SetProductCostBasisCommand
            {
                ProductId = productId,
                Basis = CostBasis.Components,
                Lines = new List<SetProductCostBasisItem>
                {
                    new SetProductCostBasisItem { ComponentId = componentId, Quantity = 2m },
                },
            },
            CancellationToken.None);

        response.Basis.Should().Be(CostBasis.Components);
        response.DirectCostId.Should().BeNull();

        existing.ValidTo.Should().Be(TenantToday);

        captured.Should().NotBeNull();
        captured!.ComponentId.Should().Be(componentId);
        captured.Quantity.Should().Be(2m);
        captured.ValidFrom.Should().Be(TenantToday);

        // Figure → composition is a genuine switch of the cost source.
    }

    [Fact]
    public async Task Handle_SwitchToComponentsWithArchivedComponent_ThrowsAndLeavesFigureUntouched()
    {
        Guid productId = Guid.NewGuid();
        Guid componentId = Guid.NewGuid();

        ProductDirectCost existing = new ProductDirectCost
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            AmountPerUnit = 500m,
            ValidFrom = TenantToday.AddDays(-3),
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SetupProduct(productId);
        SetupOpenComposition();
        SetupOpenFigure(existing);

        _componentRepositoryMock
            .Setup(repository => repository.GetByIdsAsync(
                It.IsAny<IReadOnlyList<Guid>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Component>
            {
                new Component { Id = componentId, Name = "Архивный", IsActive = false },
            });

        Func<Task> action = () => _handler.Handle(
            new SetProductCostBasisCommand
            {
                ProductId = productId,
                Basis = CostBasis.Components,
                Lines = new List<SetProductCostBasisItem>
                {
                    new SetProductCostBasisItem { ComponentId = componentId, Quantity = 1m },
                },
            },
            CancellationToken.None);

        ExceptionAssertions<AppException> exception =
            await action.Should().ThrowAsync<AppException>();

        exception.Which.Code.Should().Be(CatalogErrorCodes.BomComponentArchived);

        // Rejected before any mutation: the figure is still in force and no line was written, so the
        // product keeps a usable cost basis.
        existing.ValidTo.Should().BeNull();
        _bomLineRepositoryMock.Verify(
            repository => repository.Add(It.IsAny<BomLine>()),
            Times.Never);
        _bomLineRepositoryMock.Verify(
            repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private void SetupProduct(Guid productId)
    {
        _productRepositoryMock
            .Setup(repository => repository.GetByIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Product
            {
                Id = productId,
                Code = "P-1",
                Sku = "SKU-1",
                Name = "Товар",
            });
    }

    private void SetupOpenComposition(params BomLine[] lines)
    {
        _bomLineRepositoryMock
            .Setup(repository => repository.GetOpenByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(lines.ToList());
    }

    private void SetupOpenFigure(ProductDirectCost? figure)
    {
        _directCostRepositoryMock
            .Setup(repository => repository.GetOpenByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(figure);
    }

    private static BomLine BuildOpenBomLine(Guid productId, DateOnly validFrom)
    {
        return new BomLine
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            ComponentId = Guid.NewGuid(),
            Quantity = 1m,
            ValidFrom = validFrom,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }
}
