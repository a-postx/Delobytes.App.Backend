using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
/// SupplierRepository paging, free-text search over the name and the INN, and per-status counters.
/// The contract: case-insensitive substring, a blank term means "no filter", the search narrows the
/// set before paging, and the counters describe the searched set rather than one status tab.
/// </summary>
public class SupplierRepositorySearchTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    [Fact]
    public async Task GetPagedAsync_SearchMatchesNameFragmentInDifferentCase()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        Supplier romashka = Supplier("ООО Ромашка", "7743013902");
        Supplier lyutik = Supplier("ООО Лютик", "7743013903");

        setupContext.Suppliers.AddRange(romashka, lyutik);
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        SupplierRepository repository = new(readContext);

        // Act: the stored name is "ООО Ромашка", the term arrives in lower case.
        (int totalCount, IReadOnlyList<Supplier> items) = await repository.GetPagedAsync(
            null,
            "ромашка",
            0,
            50,
            null,
            descending: false,
            CancellationToken.None);

        // Assert
        totalCount.Should().Be(1);
        items.Should().ContainSingle().Which.Id.Should().Be(romashka.Id);
    }

    [Fact]
    public async Task GetPagedAsync_SearchMatchesInnFragment()
    {
        // Arrange: the supplier is identified by its INN as often as by its name.
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        Supplier romashka = Supplier("ООО Ромашка", "7743013902");
        Supplier lyutik = Supplier("ООО Лютик", "500100732259");

        setupContext.Suppliers.AddRange(romashka, lyutik);
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        SupplierRepository repository = new(readContext);

        // Act
        (int totalCount, IReadOnlyList<Supplier> items) = await repository.GetPagedAsync(
            null,
            "500100",
            0,
            50,
            null,
            descending: false,
            CancellationToken.None);

        // Assert
        totalCount.Should().Be(1);
        items.Should().ContainSingle().Which.Id.Should().Be(lyutik.Id);
    }

    [Fact]
    public async Task GetPagedAsync_SearchDoesNotMatchDescription()
    {
        // Arrange: only the name and the INN are searched.
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        Supplier supplier = Supplier("ООО Ромашка", "7743013902");
        supplier.Description = "unique-description-term";

        setupContext.Suppliers.Add(supplier);
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        SupplierRepository repository = new(readContext);

        // Act
        (int totalCount, IReadOnlyList<Supplier> items) = await repository.GetPagedAsync(
            null,
            "unique-description-term",
            0,
            50,
            null,
            descending: false,
            CancellationToken.None);

        // Assert
        totalCount.Should().Be(0);
        items.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task GetPagedAsync_BlankSearch_DoesNotFilter(string? search)
    {
        // Arrange: an empty or whitespace-only term must behave exactly like a missing parameter.
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        setupContext.Suppliers.AddRange(
            Supplier("ООО Ромашка", "7743013902"),
            Supplier("ООО Лютик", "7743013903"));
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        SupplierRepository repository = new(readContext);

        // Act
        (int totalCount, IReadOnlyList<Supplier> items) = await repository.GetPagedAsync(
            null,
            search,
            0,
            50,
            null,
            descending: false,
            CancellationToken.None);

        // Assert
        totalCount.Should().Be(2);
        items.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetPagedAsync_SearchWithPaging_CountsFilteredRowsAndPagesTheFilteredSet()
    {
        // Arrange: five rows match the search out of eight; paging must be applied after the
        // filter, so TotalCount reports 5 and page 2 of size 2 holds rows 3 and 4 of the match.
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        for (int i = 0; i < 5; i++)
        {
            setupContext.Suppliers.Add(Supplier($"Match {i}", $"77430139{i:D2}"));
        }

        setupContext.Suppliers.AddRange(
            Supplier("Other one", "500100732250"),
            Supplier("Other two", "500100732251"),
            Supplier("Other three", "500100732252"));
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        SupplierRepository repository = new(readContext);

        // Act: skip 2, take 2 out of the filtered set.
        (int totalCount, IReadOnlyList<Supplier> items) = await repository.GetPagedAsync(
            null,
            "match",
            2,
            2,
            "name",
            descending: false,
            CancellationToken.None);

        // Assert
        totalCount.Should().Be(5);
        items.Should().HaveCount(2);
        items.Select(s => s.Name).Should().ContainInOrder("Match 2", "Match 3");
    }

    [Fact]
    public async Task GetStatusCountsAsync_DescribesTheSearchedSetAcrossBothStatuses()
    {
        // Arrange: two active and one inactive supplier match the term; the other rows must not
        // leak into the counters, otherwise the tabs would advertise invisible suppliers.
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        setupContext.Suppliers.AddRange(
            Supplier("ООО Ромашка", "7743013902"),
            Supplier("ООО Ромашка Плюс", "7743013903"),
            Supplier("Ромашка Опт", "7743013904", isActive: false),
            Supplier("ООО Лютик", "7743013905"));
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        SupplierRepository repository = new(readContext);

        // Act
        (int active, int inactive, int all) = await repository.GetStatusCountsAsync(
            CancellationToken.None,
            "ромашка");

        // Assert
        active.Should().Be(2);
        inactive.Should().Be(1);
        all.Should().Be(3);
    }

    [Fact]
    public async Task GetPagedAsync_SortByInn_OrdersAscendingWithStablePaging()
    {
        // Arrange
        string databaseName = Guid.NewGuid().ToString();
        CatalogDbContext setupContext = BuildContext(databaseName);

        setupContext.Suppliers.AddRange(
            Supplier("Второй", "500100732251"),
            Supplier("Первый", "500100732250"),
            Supplier("Третий", "500100732252"));
        await setupContext.SaveChangesAsync();

        CatalogDbContext readContext = BuildContext(databaseName);
        SupplierRepository repository = new(readContext);

        // Act
        (int totalCount, IReadOnlyList<Supplier> items) = await repository.GetPagedAsync(
            null,
            null,
            0,
            10,
            "inn",
            descending: false,
            CancellationToken.None);

        // Assert
        totalCount.Should().Be(3);
        items.Select(s => s.Inn).Should().BeInAscendingOrder();
    }

    private static Supplier Supplier(string name, string inn, bool isActive = true)
    {
        return new Supplier
        {
            Id = Guid.NewGuid(),
            Inn = inn,
            Name = name,
            IsActive = isActive,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private CatalogDbContext BuildContext(string databaseName)
    {
        DbContextOptions<CatalogDbContext> options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        Mock<ITenantContext> tenantContextMock = new Mock<ITenantContext>();
        tenantContextMock.Setup(t => t.TenantId).Returns(_tenantId);

        return new CatalogDbContext(options, tenantContextMock.Object);
    }
}
