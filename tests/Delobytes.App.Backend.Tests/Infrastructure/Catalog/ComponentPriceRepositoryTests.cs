using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Contracts.Interfaces;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Infrastructure.Catalog;

/// <summary>
/// A composition is priced line by line, so the effective price of every component is read in one
/// batch. The batch must resolve the same version the single lookup would: the newest ValidFrom that
/// does not exceed the date, with deactivation ignored, and nothing for a component that had no
/// price yet.
/// </summary>
public class ComponentPriceRepositoryTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    [Fact]
    public async Task GetEffectiveAtAsync_Batch_ResolvesTheNewestVersionPerComponent()
    {
        // Arrange
        Guid firstId = Guid.NewGuid();
        Guid secondId = Guid.NewGuid();
        string databaseName = Guid.NewGuid().ToString();

        CatalogDbContext setupContext = BuildContext(databaseName);
        setupContext.ComponentPrices.AddRange(
            BuildPrice(firstId, pricePerUnit: 10m, validFrom: new DateOnly(2026, 1, 1)),
            BuildPrice(firstId, pricePerUnit: 20m, validFrom: new DateOnly(2026, 3, 1)),
            BuildPrice(secondId, pricePerUnit: 5m, validFrom: new DateOnly(2026, 2, 1)),
            BuildPrice(secondId, pricePerUnit: 99m, validFrom: new DateOnly(2026, 12, 1)));
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        ComponentPriceRepository repository = new ComponentPriceRepository(readContext);

        // Act
        IReadOnlyDictionary<Guid, ComponentPrice> prices = await repository.GetEffectiveAtAsync(
            new[] { firstId, secondId, firstId },
            new DateOnly(2026, 3, 15),
            CancellationToken.None);

        // Assert
        prices.Should().HaveCount(2);
        prices[firstId].PricePerUnit.Should().Be(20m, "the March version supersedes the January one");
        prices[secondId].PricePerUnit.Should().Be(5m, "a version that starts later is not effective yet");
    }

    [Fact]
    public async Task GetEffectiveAtAsync_Batch_OmitsAComponentThatHadNoPriceByTheDate()
    {
        // Arrange
        Guid pricedId = Guid.NewGuid();
        Guid futureId = Guid.NewGuid();
        string databaseName = Guid.NewGuid().ToString();

        CatalogDbContext setupContext = BuildContext(databaseName);
        setupContext.ComponentPrices.AddRange(
            BuildPrice(pricedId, pricePerUnit: 100m, validFrom: new DateOnly(2026, 1, 1)),
            BuildPrice(futureId, pricePerUnit: 50m, validFrom: new DateOnly(2026, 6, 1)));
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        ComponentPriceRepository repository = new ComponentPriceRepository(readContext);

        // Act
        IReadOnlyDictionary<Guid, ComponentPrice> prices = await repository.GetEffectiveAtAsync(
            new[] { pricedId, futureId },
            new DateOnly(2026, 3, 1),
            CancellationToken.None);

        // Assert
        prices.Should().ContainKey(pricedId);
        prices.Should().NotContainKey(futureId, "the component had no price on that date");
    }

    [Fact]
    public async Task GetEffectiveAtAsync_Batch_WithNoComponents_ReturnsEmptyWithoutReading()
    {
        // Arrange
        CatalogDbContext readContext = BuildContext(Guid.NewGuid().ToString());
        ComponentPriceRepository repository = new ComponentPriceRepository(readContext);

        // Act
        IReadOnlyDictionary<Guid, ComponentPrice> prices = await repository.GetEffectiveAtAsync(
            Array.Empty<Guid>(),
            new DateOnly(2026, 3, 1),
            CancellationToken.None);

        // Assert
        prices.Should().BeEmpty();
    }

    private static ComponentPrice BuildPrice(Guid componentId, decimal pricePerUnit, DateOnly validFrom)
    {
        return new ComponentPrice
        {
            Id = Guid.NewGuid(),
            ComponentId = componentId,
            PricePerUnit = pricePerUnit,
            Quantity = 1m,
            ValidFrom = validFrom,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private CatalogDbContext BuildContext(string databaseName)
    {
        DbContextOptions<CatalogDbContext> options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        Mock<ITenantContext> tenantContextMock = new Mock<ITenantContext>();
        tenantContextMock.Setup(context => context.TenantId).Returns(_tenantId);

        return new CatalogDbContext(options, tenantContextMock.Object);
    }
}
