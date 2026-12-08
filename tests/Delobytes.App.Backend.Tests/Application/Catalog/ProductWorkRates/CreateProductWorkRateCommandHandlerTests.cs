using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Commands.ProductWorkRates;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Errors;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.ProductWorkRates;

public class CreateProductWorkRateCommandHandlerTests
{
    private readonly Mock<IProductWorkRateRepository> _repositoryMock = new();
    private readonly Mock<IWorkRateRepository> _workRateRepositoryMock = new();

    private CreateProductWorkRateCommandHandler BuildHandler()
    {
        _repositoryMock
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        // Default to "no history yet, nothing active": individual tests override these to exercise
        // the supersede and duplicate-date paths.
        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ProductWorkRate>());

        _repositoryMock
            .Setup(r => r.GetActiveByProductIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProductWorkRate?)null);

        return new CreateProductWorkRateCommandHandler(
            _repositoryMock.Object,
            _workRateRepositoryMock.Object);
    }

    private static WorkRate BuildWorkRate(Guid id)
        => new WorkRate
        {
            Id = id,
            Name = "Базовая ставка",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

    [Fact]
    public async Task Handle_ValidCommand_AddsVersionedRate()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();

        _workRateRepositoryMock
            .Setup(r => r.GetByIdAsync(workRateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildWorkRate(workRateId));

        CreateProductWorkRateCommandHandler handler = BuildHandler();

        CreateProductWorkRateCommand command = new CreateProductWorkRateCommand
        {
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 8,
            ValidFrom = new DateOnly(2026, 4, 1),
        };

        CreateProductWorkRateResponse response =
            await handler.Handle(command, CancellationToken.None);

        response.Id.Should().NotBe(Guid.Empty);

        _repositoryMock.Verify(
            r => r.Add(It.Is<ProductWorkRate>(rate =>
                rate.ProductId == productId &&
                rate.WorkRateId == workRateId &&
                rate.AssemblyRatePerDay == 8 &&
                rate.ValidFrom == new DateOnly(2026, 4, 1) &&
                rate.Status == ProductWorkRateStatus.Active)),
            Times.Once);

        _repositoryMock.Verify(
            r => r.SaveChangesAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // ── Этап 5: автоматическая фиксация снапшота ─────────────────────────────────────

    // ── Supersede-on-create ──────────────────────────────────────────────────────────────────

    private static ProductWorkRate BuildActiveRate(Guid productId, Guid workRateId, DateOnly validFrom)
        => new ProductWorkRate
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 10,
            ValidFrom = validFrom,
            Status = ProductWorkRateStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow.AddMonths(-1),
        };

    [Fact]
    public async Task Handle_SecondVersion_DeactivatesPreviousActiveRate()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();

        ProductWorkRate previousRate = BuildActiveRate(productId, workRateId, new DateOnly(2026, 1, 1));

        _workRateRepositoryMock
            .Setup(r => r.GetByIdAsync(workRateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildWorkRate(workRateId));

        CreateProductWorkRateCommandHandler handler = BuildHandler();

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { previousRate });

        _repositoryMock
            .Setup(r => r.GetActiveByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(previousRate);

        CreateProductWorkRateCommand command = new CreateProductWorkRateCommand
        {
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 20,
            ValidFrom = new DateOnly(2026, 6, 1),
        };

        await handler.Handle(command, CancellationToken.None);

        previousRate.Status.Should().Be(ProductWorkRateStatus.Superseded);
        previousRate.UpdatedAt.Should().NotBeNull();

        _repositoryMock.Verify(
            r => r.Add(It.Is<ProductWorkRate>(rate => rate.Status == ProductWorkRateStatus.Active && rate.ValidFrom == new DateOnly(2026, 6, 1))),
            Times.Once);

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_DuplicateValidFromForSameProduct_ThrowsValidFromConflict()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();
        DateOnly sharedDate = new DateOnly(2026, 3, 1);

        ProductWorkRate existingRate = BuildActiveRate(productId, workRateId, sharedDate);

        _workRateRepositoryMock
            .Setup(r => r.GetByIdAsync(workRateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildWorkRate(workRateId));

        CreateProductWorkRateCommandHandler handler = BuildHandler();

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { existingRate });

        CreateProductWorkRateCommand command = new CreateProductWorkRateCommand
        {
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 20,
            ValidFrom = sharedDate,
        };

        Func<Task> action = () => handler.Handle(command, CancellationToken.None);

        AppException exception = (await action.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductWorkRateValidFromConflict);

        _repositoryMock.Verify(r => r.Add(It.IsAny<ProductWorkRate>()), Times.Never);
        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_NoActiveVersion_DoesNotDeactivateAnythingAndDoesNotThrow()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();

        _workRateRepositoryMock
            .Setup(r => r.GetByIdAsync(workRateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildWorkRate(workRateId));

        CreateProductWorkRateCommandHandler handler = BuildHandler();

        // BuildHandler's defaults already return no history and no active rate; this test just
        // asserts the handler tolerates that instead of throwing or trying to deactivate null.
        CreateProductWorkRateCommand command = new CreateProductWorkRateCommand
        {
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 8,
            ValidFrom = new DateOnly(2026, 7, 1),
        };

        Func<Task> action = () => handler.Handle(command, CancellationToken.None);

        await action.Should().NotThrowAsync();

        _repositoryMock.Verify(
            r => r.Add(It.Is<ProductWorkRate>(rate => rate.Status == ProductWorkRateStatus.Active)),
            Times.Once);

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ActiveVersionPresent_SupersedesItAndLeavesItsRemovedFromNull()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();

        ProductWorkRate previousRate = BuildActiveRate(productId, workRateId, new DateOnly(2026, 1, 1));

        _workRateRepositoryMock
            .Setup(r => r.GetByIdAsync(workRateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildWorkRate(workRateId));

        CreateProductWorkRateCommandHandler handler = BuildHandler();

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { previousRate });

        _repositoryMock
            .Setup(r => r.GetActiveByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(previousRate);

        CreateProductWorkRateCommand command = new CreateProductWorkRateCommand
        {
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 20,
            ValidFrom = new DateOnly(2026, 6, 1),
        };

        await handler.Handle(command, CancellationToken.None);

        previousRate.Status.Should().Be(ProductWorkRateStatus.Superseded);
        previousRate.RemovedFrom.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ExistingVersionRemoved_KeepsItRemovedWithItsRemovalDate()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();
        DateOnly removedFrom = new DateOnly(2026, 2, 10);

        // The lookup is status-filtered, so a removed row is not returned as the supersede target:
        // appending a version must never bring a withdrawn rate back into force.
        ProductWorkRate removedRate = new ProductWorkRate
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 10,
            ValidFrom = new DateOnly(2026, 1, 1),
            Status = ProductWorkRateStatus.Removed,
            RemovedFrom = removedFrom,
            CreatedAt = DateTimeOffset.UtcNow.AddMonths(-1),
        };

        _workRateRepositoryMock
            .Setup(r => r.GetByIdAsync(workRateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(BuildWorkRate(workRateId));

        CreateProductWorkRateCommandHandler handler = BuildHandler();

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { removedRate });

        _repositoryMock
            .Setup(r => r.GetActiveByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProductWorkRate?)null);

        CreateProductWorkRateCommand command = new CreateProductWorkRateCommand
        {
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 20,
            ValidFrom = new DateOnly(2026, 6, 1),
        };

        await handler.Handle(command, CancellationToken.None);

        removedRate.Status.Should().Be(ProductWorkRateStatus.Removed);
        removedRate.RemovedFrom.Should().Be(removedFrom);
        removedRate.UpdatedAt.Should().BeNull();

        _repositoryMock.Verify(
            r => r.Add(It.Is<ProductWorkRate>(rate => rate.Status == ProductWorkRateStatus.Active)),
            Times.Once);
    }
}
