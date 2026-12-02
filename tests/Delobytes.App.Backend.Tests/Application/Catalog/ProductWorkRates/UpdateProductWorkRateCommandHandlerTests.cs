using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Commands.ProductWorkRates;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Tests.Infrastructure;
using FluentAssertions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.ProductWorkRates;

/// <summary>
/// Unit tests for UpdateProductWorkRateCommandHandler, run against mocked repositories.
///
/// A correction is only allowed while the version has not started: from its ValidFrom onwards cost
/// calculations resolve against it, so rewriting it there would change figures already reported.
/// The date is the tenant's local calendar day, which is why it is fixed here rather than read from
/// the machine clock.
///
/// The RowVersion concurrency token is enforced by EF Core's SaveChangesAsync against a real
/// database (DbUpdateConcurrencyException -> AppException with ErrorCodes.Common.Conflict, via
/// SaveChangesWithConflictTranslationAsync). A mocked IProductWorkRateRepository never calls
/// SaveChangesAsync on a real DbContext, so no unit test here can exercise that path.
/// </summary>
public class UpdateProductWorkRateCommandHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();

    // Deliberately not the UTC date: the correction boundary is a tenant-local calendar date.
    private static readonly DateOnly TenantToday = new DateOnly(2026, 11, 9);

    private readonly Mock<IProductWorkRateRepository> _repositoryMock = new();
    private readonly Mock<IWorkRateRepository> _workRateRepositoryMock = new();

    private UpdateProductWorkRateCommandHandler BuildHandler()
    {
        _repositoryMock
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        return new UpdateProductWorkRateCommandHandler(
            _repositoryMock.Object,
            _workRateRepositoryMock.Object,
            TenantTimeTestDoubles.TenantContext(TenantId).Object,
            TenantTimeTestDoubles.TenantTimeService(TenantId, TenantToday).Object);
    }

    private static ProductWorkRate BuildRate(
        Guid productId,
        Guid workRateId,
        DateOnly validFrom,
        ProductWorkRateStatus status = ProductWorkRateStatus.Active,
        DateOnly? removedFrom = null)
        => new ProductWorkRate
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 10,
            ValidFrom = validFrom,
            Status = status,
            RemovedFrom = removedFrom,
            CreatedAt = DateTimeOffset.UtcNow.AddMonths(-1),
        };

    [Fact]
    public async Task Handle_ValidCorrection_UpdatesFields()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();

        ProductWorkRate rate = BuildRate(productId, workRateId, TenantToday);

        _repositoryMock
            .Setup(r => r.GetByIdAsync(rate.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rate);

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ProductWorkRate>());

        UpdateProductWorkRateCommandHandler handler = BuildHandler();

        UpdateProductWorkRateCommand command = new UpdateProductWorkRateCommand
        {
            Id = rate.Id,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 25,
            ValidFrom = new DateOnly(2026, 12, 1),
        };

        await handler.Handle(command, CancellationToken.None);

        rate.AssemblyRatePerDay.Should().Be(25);
        rate.ValidFrom.Should().Be(new DateOnly(2026, 12, 1));
        rate.WorkRateId.Should().Be(workRateId);

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_VersionThatAlreadyStarted_IsRefusedAndWritesNothing()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();

        ProductWorkRate rate = BuildRate(productId, workRateId, TenantToday.AddDays(-1));

        _repositoryMock
            .Setup(r => r.GetByIdAsync(rate.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rate);

        UpdateProductWorkRateCommandHandler handler = BuildHandler();

        UpdateProductWorkRateCommand command = new UpdateProductWorkRateCommand
        {
            Id = rate.Id,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 25,
            ValidFrom = TenantToday.AddDays(1),
        };

        Func<Task> action = () => handler.Handle(command, CancellationToken.None);

        AppException exception = (await action.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductWorkRateCorrectionNotAllowed);

        rate.AssemblyRatePerDay.Should().Be(10);
        rate.ValidFrom.Should().Be(TenantToday.AddDays(-1));

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_ValidFromMovedIntoPast_IsRefused()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();

        ProductWorkRate rate = BuildRate(productId, workRateId, TenantToday);

        _repositoryMock
            .Setup(r => r.GetByIdAsync(rate.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rate);

        UpdateProductWorkRateCommandHandler handler = BuildHandler();

        UpdateProductWorkRateCommand command = new UpdateProductWorkRateCommand
        {
            Id = rate.Id,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 12,
            ValidFrom = TenantToday.AddDays(-5),
        };

        Func<Task> action = () => handler.Handle(command, CancellationToken.None);

        AppException exception = (await action.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductWorkRateValidFromInPast);

        rate.AssemblyRatePerDay.Should().Be(10);
        rate.ValidFrom.Should().Be(TenantToday);

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_SupersededVersion_IsRefused()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();

        ProductWorkRate rate = BuildRate(
            productId,
            workRateId,
            TenantToday.AddMonths(-2),
            ProductWorkRateStatus.Superseded);

        _repositoryMock
            .Setup(r => r.GetByIdAsync(rate.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rate);

        UpdateProductWorkRateCommandHandler handler = BuildHandler();

        UpdateProductWorkRateCommand command = new UpdateProductWorkRateCommand
        {
            Id = rate.Id,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 15,
            ValidFrom = TenantToday,
        };

        Func<Task> action = () => handler.Handle(command, CancellationToken.None);

        AppException exception = (await action.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductWorkRateNotFound);

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_RemovedVersion_IsRefusedAndKeepsItsRemovalDate()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();
        DateOnly removedFrom = TenantToday.AddMonths(-2);

        ProductWorkRate rate = BuildRate(
            productId,
            workRateId,
            TenantToday.AddMonths(-3),
            ProductWorkRateStatus.Removed,
            removedFrom);

        _repositoryMock
            .Setup(r => r.GetByIdAsync(rate.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rate);

        UpdateProductWorkRateCommandHandler handler = BuildHandler();

        UpdateProductWorkRateCommand command = new UpdateProductWorkRateCommand
        {
            Id = rate.Id,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 15,
            ValidFrom = TenantToday,
        };

        Func<Task> action = () => handler.Handle(command, CancellationToken.None);

        AppException exception = (await action.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductWorkRateNotFound);

        rate.Status.Should().Be(ProductWorkRateStatus.Removed);
        rate.RemovedFrom.Should().Be(removedFrom);
        rate.AssemblyRatePerDay.Should().Be(10);

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_ValidFromNotStrictlyLaterThanAnotherVersion_IsRefused()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();

        ProductWorkRate rate = BuildRate(productId, workRateId, TenantToday);
        ProductWorkRate laterVersion = BuildRate(productId, workRateId, TenantToday.AddMonths(1));

        _repositoryMock
            .Setup(r => r.GetByIdAsync(rate.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rate);

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { rate, laterVersion });

        UpdateProductWorkRateCommandHandler handler = BuildHandler();

        UpdateProductWorkRateCommand command = new UpdateProductWorkRateCommand
        {
            Id = rate.Id,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 12,
            ValidFrom = TenantToday.AddDays(7), // earlier than laterVersion.ValidFrom
        };

        Func<Task> action = () => handler.Handle(command, CancellationToken.None);

        AppException exception = (await action.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductWorkRateValidFromNotLatest);

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_DuplicateValidFromAgainstAnotherVersion_IsRefused()
    {
        Guid productId = Guid.NewGuid();
        Guid workRateId = Guid.NewGuid();
        DateOnly sharedDate = TenantToday.AddMonths(1);

        ProductWorkRate rate = BuildRate(productId, workRateId, TenantToday);
        ProductWorkRate otherVersion = BuildRate(productId, workRateId, sharedDate);

        _repositoryMock
            .Setup(r => r.GetByIdAsync(rate.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rate);

        _repositoryMock
            .Setup(r => r.GetByProductIdAsync(productId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { rate, otherVersion });

        UpdateProductWorkRateCommandHandler handler = BuildHandler();

        UpdateProductWorkRateCommand command = new UpdateProductWorkRateCommand
        {
            Id = rate.Id,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 12,
            ValidFrom = sharedDate,
        };

        Func<Task> action = () => handler.Handle(command, CancellationToken.None);

        AppException exception = (await action.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductWorkRateValidFromConflict);

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_UnknownWorkRateId_IsRefused()
    {
        Guid productId = Guid.NewGuid();
        Guid oldWorkRateId = Guid.NewGuid();
        Guid newWorkRateId = Guid.NewGuid();

        ProductWorkRate rate = BuildRate(productId, oldWorkRateId, TenantToday);

        _repositoryMock
            .Setup(r => r.GetByIdAsync(rate.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(rate);

        _workRateRepositoryMock
            .Setup(r => r.GetByIdAsync(newWorkRateId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((WorkRate?)null);

        UpdateProductWorkRateCommandHandler handler = BuildHandler();

        UpdateProductWorkRateCommand command = new UpdateProductWorkRateCommand
        {
            Id = rate.Id,
            WorkRateId = newWorkRateId,
            AssemblyRatePerDay = 12,
            ValidFrom = TenantToday,
        };

        Func<Task> action = () => handler.Handle(command, CancellationToken.None);

        AppException exception = (await action.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.WorkRateNotFound);

        _repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
