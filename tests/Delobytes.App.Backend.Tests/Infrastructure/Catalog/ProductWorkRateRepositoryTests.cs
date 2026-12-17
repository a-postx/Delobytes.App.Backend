using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Contracts.Interfaces;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Infrastructure.Catalog;

/// <summary>
/// Guards the single source of the group filter definition: the paged list and the filter counters
/// are built from the same predicate, so a counter must always match the page it describes.
/// </summary>
public class ProductWorkRateRepositoryTests
{
    [Fact]
    public async Task GetGroupCountsAsync_MatchesTheProductsEachFilterReturns()
    {
        // Arrange: A has an active version, B only a superseded one, C both, D no versions at all.
        Guid tenantId = Guid.NewGuid();
        DbContextOptions<CatalogDbContext> options = BuildOptions();
        WorkRate workRate = BuildWorkRate();
        Product activeOnly = BuildProduct("Только активная");
        Product inactiveOnly = BuildProduct("Только история");
        Product both = BuildProduct("Обе версии");
        Product withoutVersions = BuildProduct("Без норм");

        using (CatalogDbContext seedContext = BuildContext(options, tenantId))
        {
            seedContext.WorkRates.Add(workRate);
            seedContext.Products.AddRange(activeOnly, inactiveOnly, both, withoutVersions);
            seedContext.ProductWorkRates.AddRange(
                BuildRate(activeOnly, workRate, new DateOnly(2026, 1, 1), ProductWorkRateStatus.Active),
                BuildRate(inactiveOnly, workRate, new DateOnly(2026, 1, 1), ProductWorkRateStatus.Superseded),
                BuildRate(both, workRate, new DateOnly(2026, 1, 1), ProductWorkRateStatus.Active),
                BuildRate(both, workRate, new DateOnly(2026, 2, 1), ProductWorkRateStatus.Superseded));

            await seedContext.SaveChangesAsync();
        }

        using CatalogDbContext readContext = BuildContext(options, tenantId);
        ProductWorkRateRepository repository = new ProductWorkRateRepository(readContext);

        // Act
        (int active, int inactive, int all) = await repository.GetGroupCountsAsync(null, null, CancellationToken.None);

        // Assert: the counters describe products, and a product carrying both statuses counts once
        // in each group but only once in "all".
        active.Should().Be(2);
        inactive.Should().Be(2);
        all.Should().Be(3);

        (await ProductIdsForAsync(repository, ProductWorkRateGroupFilter.Active))
            .Should().BeEquivalentTo(new[] { activeOnly.Id, both.Id });
        (await ProductIdsForAsync(repository, ProductWorkRateGroupFilter.Inactive))
            .Should().BeEquivalentTo(new[] { inactiveOnly.Id, both.Id });
        (await ProductIdsForAsync(repository, ProductWorkRateGroupFilter.All))
            .Should().BeEquivalentTo(new[] { activeOnly.Id, inactiveOnly.Id, both.Id });

        // The page and the counter agree for every group, which is the invariant that used to sit in
        // two separate predicate definitions.
        (await ProductIdsForAsync(repository, ProductWorkRateGroupFilter.Active)).Should().HaveCount(active);
        (await ProductIdsForAsync(repository, ProductWorkRateGroupFilter.Inactive)).Should().HaveCount(inactive);
        (await ProductIdsForAsync(repository, ProductWorkRateGroupFilter.All)).Should().HaveCount(all);
    }

    [Fact]
    public async Task GetPagedByProductAsync_ProductIdFilter_ReturnsOnlyTheRequestedProduct()
    {
        Guid tenantId = Guid.NewGuid();
        DbContextOptions<CatalogDbContext> options = BuildOptions();
        WorkRate workRate = BuildWorkRate();
        Product target = BuildProduct("Целевой");
        Product other = BuildProduct("Другой");

        using (CatalogDbContext seedContext = BuildContext(options, tenantId))
        {
            seedContext.WorkRates.Add(workRate);
            seedContext.Products.AddRange(target, other);
            seedContext.ProductWorkRates.AddRange(
                BuildRate(target, workRate, new DateOnly(2026, 1, 1), ProductWorkRateStatus.Active),
                BuildRate(other, workRate, new DateOnly(2026, 1, 1), ProductWorkRateStatus.Active));

            await seedContext.SaveChangesAsync();
        }

        using CatalogDbContext readContext = BuildContext(options, tenantId);
        ProductWorkRateRepository repository = new ProductWorkRateRepository(readContext);

        (int totalCount, IReadOnlyList<ProductWorkRate> rates) = await repository.GetPagedByProductAsync(
            ProductWorkRateGroupFilter.All,
            search: null,
            productId: target.Id,
            skipProducts: 0,
            takeProducts: 50,
            sortBy: "productName",
            descending: false,
            CancellationToken.None);

        totalCount.Should().Be(1);
        rates.Should().ContainSingle();
        rates[0].ProductId.Should().Be(target.Id);

        (int active, int inactive, int all) = await repository.GetGroupCountsAsync(
            null,
            target.Id,
            CancellationToken.None);

        active.Should().Be(1);
        inactive.Should().Be(0);
        all.Should().Be(1);
    }

    private static async Task<IReadOnlyList<Guid>> ProductIdsForAsync(
        ProductWorkRateRepository repository,
        ProductWorkRateGroupFilter filter)
    {
        (int _, IReadOnlyList<ProductWorkRate> rates) = await repository.GetPagedByProductAsync(
            filter,
            search: null,
            productId: null,
            skipProducts: 0,
            takeProducts: 50,
            sortBy: "productName",
            descending: false,
            CancellationToken.None);

        return rates.Select(r => r.ProductId).Distinct().ToList();
    }

    private static DbContextOptions<CatalogDbContext> BuildOptions()
    {
        return new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase("product-work-rate-repository-tests-" + Guid.NewGuid())
            .Options;
    }

    private static CatalogDbContext BuildContext(
        DbContextOptions<CatalogDbContext> options,
        Guid tenantId)
    {
        Mock<ITenantContext> tenantContextMock = new Mock<ITenantContext>();
        tenantContextMock.Setup(context => context.TenantId).Returns(tenantId);
        return new CatalogDbContext(options, tenantContextMock.Object);
    }

    private static Product BuildProduct(string name)
    {
        return new Product
        {
            Id = Guid.NewGuid(),
            Code = "P-" + Guid.NewGuid().ToString("N")[..8],
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            Name = name,
            CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };
    }

    private static WorkRate BuildWorkRate()
    {
        return new WorkRate
        {
            Id = Guid.NewGuid(),
            Name = "Сборщик",
            IsActive = true,
            CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };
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
            WorkRateId = workRate.Id,
            AssemblyRatePerDay = 8,
            ValidFrom = validFrom,
            Status = status,
            CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        };
    }
}
