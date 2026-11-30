using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Commands.BomLines;
using Delobytes.App.Backend.Catalog.Application.Commands.Components;
using Delobytes.App.Backend.Catalog.Application.Commands.ProductWorkRates;
using Delobytes.App.Backend.Catalog.Application.Commands.WorkRates;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog.CostCalculation;

/// <summary>
/// End-to-end checks for the automatic snapshot capture added in Этап 5.
///
/// The handlers are wired to the real repositories, the real calculator and the real snapshot
/// service over an in-memory database. A mock-only test can confirm that CaptureBeforeChangeAsync
/// was invoked, but it cannot confirm that the figures captured were the ones in force *before*
/// the change — that only shows up when the snapshot is actually calculated against the same
/// DbContext that is about to be mutated.
/// </summary>
public class CostSnapshotTriggerIntegrationTests : IDisposable
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private readonly CatalogDbContext _context;
    private readonly ProductCostSnapshotService _snapshotService;
    private readonly BomLineRepository _bomLineRepository;
    private readonly ComponentPriceRepository _componentPriceRepository;
    private readonly ProductWorkRateRepository _productWorkRateRepository;
    private readonly WorkRateVersionRepository _workRateVersionRepository;
    private readonly ProductDirectCostRepository _directCostRepository;
    private readonly ComponentRepository _componentRepository;
    private readonly DateOnly _today;

    public CostSnapshotTriggerIntegrationTests()
    {
        DbContextOptions<CatalogDbContext> options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase("catalog-cost-snapshot-trigger-" + Guid.NewGuid())
            .Options;

        Mock<ITenantContext> tenantContextMock = new Mock<ITenantContext>();
        tenantContextMock.Setup(context => context.TenantId).Returns(TenantId);

        _context = new CatalogDbContext(options, tenantContextMock.Object);

        _bomLineRepository = new BomLineRepository(_context);
        _componentPriceRepository = new ComponentPriceRepository(_context);
        _productWorkRateRepository = new ProductWorkRateRepository(_context);
        _workRateVersionRepository = new WorkRateVersionRepository(_context);
        _directCostRepository = new ProductDirectCostRepository(_context);
        _componentRepository = new ComponentRepository(_context);

        ProductCostCalculator calculator = new ProductCostCalculator(
            _bomLineRepository,
            _componentPriceRepository,
            _productWorkRateRepository,
            _workRateVersionRepository,
            _directCostRepository);

        // The tenant's calendar day is pinned: the snapshot must be dated by it, not by the UTC
        // date the machine happens to be on.
        _today = new DateOnly(2026, 11, 9);

        _snapshotService = new ProductCostSnapshotService(
            new ProductCostSnapshotRepository(_context),
            calculator,
            tenantContextMock.Object,
            TenantTimeTestDoubles.TenantTimeService(TenantId, _today).Object,
            TimeProvider.System);
    }

    public void Dispose()
    {
        _context.Dispose();
    }

    [Fact]
    public async Task ComponentPriceChange_CapturesCostThatWasInForceBeforeTheChange()
    {
        Guid productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        Component component = await SeedComponentAsync("Ткань", ComponentCategory.Material, pricePerUnit: 100m);
        await SeedBomLineAsync(productId, component.Id, quantity: 2m);

        // The baseline the user would see in the UI right now: 2 * 100 = 200.
        CostBreakdown beforeChange = await CalculateAsync(productId);
        beforeChange.TotalCost.Should().Be(200m);

        CreateComponentPriceCommandHandler handler = new CreateComponentPriceCommandHandler(
            _componentRepository,
            _componentPriceRepository,
            _bomLineRepository,
            _snapshotService);

        await handler.Handle(
            new CreateComponentPriceCommand
            {
                ComponentId = component.Id,
                PricePerUnit = 400m,
                ValidFrom = _today.AddDays(-1),
            },
            CancellationToken.None);

        await _context.SaveChangesAsync();

        CostBreakdown afterChange = await CalculateAsync(productId);
        afterChange.TotalCost.Should().Be(800m);

        List<ProductCostSnapshot> snapshots = await _context.ProductCostSnapshots
            .Where(snapshot => snapshot.ProductId == productId)
            .ToListAsync();

        snapshots.Should().ContainSingle();
        snapshots[0].TriggerReason.Should().Be("ComponentPriceChanged");

        // The snapshot must hold the price that was in force before the change, not the new one.
        snapshots[0].TotalCost.Should().Be(200m);
        snapshots[0].MaterialCost.Should().Be(200m);
    }

    [Fact]
    public async Task ComponentUsedByFiveProducts_CreatesOneSnapshotPerProduct()
    {
        Component component = await SeedComponentAsync("Ткань", ComponentCategory.Material, pricePerUnit: 100m);
        List<Guid> productIds = new List<Guid>();

        for (int i = 0; i < 5; i++)
        {
            Guid productId = Guid.NewGuid();
            productIds.Add(productId);
            await SeedProductAsync(productId);
            await SeedBomLineAsync(productId, component.Id, quantity: 1m);
        }

        CreateComponentPriceCommandHandler handler = new CreateComponentPriceCommandHandler(
            _componentRepository,
            _componentPriceRepository,
            _bomLineRepository,
            _snapshotService);

        await handler.Handle(
            new CreateComponentPriceCommand
            {
                ComponentId = component.Id,
                PricePerUnit = 200m,
                ValidFrom = _today.AddDays(-1),
            },
            CancellationToken.None);

        await _context.SaveChangesAsync();

        List<ProductCostSnapshot> snapshots = await _context.ProductCostSnapshots.ToListAsync();

        // One snapshot per product, not a single shared row.
        snapshots.Should().HaveCount(5);
        snapshots.Select(snapshot => snapshot.ProductId)
            .Should()
            .BeEquivalentTo(productIds);
        snapshots.Should().OnlyContain(snapshot =>
            snapshot.TotalCost == 100m
            && snapshot.TriggerReason == "ComponentPriceChanged");
    }

    [Fact]
    public async Task TwoChangesOfTheSameInputOnTheSameDay_DoNotCreateDuplicateSnapshots()
    {
        Guid productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        Component component = await SeedComponentAsync("Ткань", ComponentCategory.Material, pricePerUnit: 100m);
        await SeedBomLineAsync(productId, component.Id, quantity: 1m);

        CreateComponentPriceCommandHandler handler = new CreateComponentPriceCommandHandler(
            _componentRepository,
            _componentPriceRepository,
            _bomLineRepository,
            _snapshotService);

        await handler.Handle(
            new CreateComponentPriceCommand
            {
                ComponentId = component.Id,
                PricePerUnit = 150m,
                ValidFrom = _today.AddDays(-1),
            },
            CancellationToken.None);

        await _context.SaveChangesAsync();

        await handler.Handle(
            new CreateComponentPriceCommand
            {
                ComponentId = component.Id,
                PricePerUnit = 175m,
                ValidFrom = _today.AddDays(-1),
            },
            CancellationToken.None);

        await _context.SaveChangesAsync();

        List<ProductCostSnapshot> snapshots = await _context.ProductCostSnapshots
            .Where(snapshot => snapshot.ProductId == productId)
            .ToListAsync();

        // The idempotency rule from Этап 4 has to survive the new automatic trigger: the first
        // change of the day captures the state in force, the second one adds nothing.
        snapshots.Should().ContainSingle();
        snapshots[0].TotalCost.Should().Be(100m);
    }

    [Fact]
    public async Task BomChange_CapturesCompositionThatWasInForceBeforeTheChange()
    {
        Guid productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        Component component = await SeedComponentAsync("Ткань", ComponentCategory.Material, pricePerUnit: 100m);
        await SeedBomLineAsync(productId, component.Id, quantity: 2m);

        // The original line has to be visible to the calculator before the handler replaces it.
        (await CalculateAsync(productId)).TotalCost.Should().Be(200m);

        CreateBomLineCommandHandler handler = new CreateBomLineCommandHandler(
            _bomLineRepository,
            _componentRepository,
            _directCostRepository,
            _snapshotService);

        await handler.Handle(
            new CreateBomLineCommand
            {
                ProductId = productId,
                ComponentId = component.Id,
                Quantity = 5m,
                ValidFrom = _today,
            },
            CancellationToken.None);

        await _context.SaveChangesAsync();

        List<ProductCostSnapshot> snapshots = await _context.ProductCostSnapshots
            .Where(snapshot => snapshot.ProductId == productId)
            .ToListAsync();

        // 2 * 100 from the composition being replaced, not 5 * 100 from the new one.
        snapshots.Should().ContainSingle();
        snapshots[0].TriggerReason.Should().Be("BomChanged");
        snapshots[0].TotalCost.Should().Be(200m);
    }

    [Fact]
    public async Task BomLineRemoval_StopsChargingTheComponentAndCapturesTheCostBeforeIt()
    {
        Guid productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        Component keptComponent = await SeedComponentAsync("Ткань", ComponentCategory.Material, pricePerUnit: 100m);
        Component removedComponent = await SeedComponentAsync("Фурнитура", ComponentCategory.Material, pricePerUnit: 50m);

        BomLine keptLine = await SeedBomLineAsync(productId, keptComponent.Id, quantity: 2m);
        BomLine removedLine = await SeedBomLineAsync(productId, removedComponent.Id, quantity: 4m);

        // Baseline: 2 * 100 + 4 * 50 = 400.
        (await CalculateAsync(productId)).TotalCost.Should().Be(400m);

        DeleteBomLineCommandHandler handler = new DeleteBomLineCommandHandler(
            _bomLineRepository,
            _snapshotService,
            TenantTimeTestDoubles.TenantContext(TenantId).Object,
            TenantTimeTestDoubles.TenantTimeService(TenantId, _today).Object);

        await handler.Handle(new DeleteBomLineCommand { Id = removedLine.Id }, CancellationToken.None);

        await _context.SaveChangesAsync();

        // The removed component no longer contributes: 2 * 100 = 200. Before the interval existed
        // this figure stayed at 400 forever, because the flag said the row was inactive while the
        // resolver never looked at it.
        (await CalculateAsync(productId)).TotalCost.Should().Be(200m);

        // The kept line was never closed by the removal.
        keptLine.ValidTo.Should().BeNull();

        List<ProductCostSnapshot> snapshots = await _context.ProductCostSnapshots
            .Where(snapshot => snapshot.ProductId == productId)
            .ToListAsync();

        // The snapshot holds the composition as it was immediately before the removal.
        snapshots.Should().ContainSingle();
        snapshots[0].TriggerReason.Should().Be("BomLineRemoved");
        snapshots[0].TotalCost.Should().Be(400m);
        snapshots[0].MaterialCost.Should().Be(400m);
    }

    [Fact]
    public async Task ComponentPriceChange_IgnoresProductsWhoseBomLineEnded()
    {
        Component component = await SeedComponentAsync("Ткань", ComponentCategory.Material, pricePerUnit: 100m);

        Guid liveProductId = Guid.NewGuid();
        await SeedProductAsync(liveProductId);
        await SeedBomLineAsync(liveProductId, component.Id, quantity: 1m);

        Guid archivedProductId = Guid.NewGuid();
        await SeedProductAsync(archivedProductId);
        await SeedBomLineAsync(archivedProductId, component.Id, quantity: 1m, validTo: _today.AddDays(-10));

        IReadOnlyList<Guid> affectedProductIds = await _bomLineRepository
            .GetProductIdsByComponentIdAsync(component.Id, CancellationToken.None);

        affectedProductIds.Should().ContainSingle();
        affectedProductIds[0].Should().Be(liveProductId);

        CreateComponentPriceCommandHandler handler = new CreateComponentPriceCommandHandler(
            _componentRepository,
            _componentPriceRepository,
            _bomLineRepository,
            _snapshotService);

        await handler.Handle(
            new CreateComponentPriceCommand
            {
                ComponentId = component.Id,
                PricePerUnit = 300m,
                ValidFrom = _today.AddDays(-1),
            },
            CancellationToken.None);

        await _context.SaveChangesAsync();

        List<ProductCostSnapshot> snapshots = await _context.ProductCostSnapshots.ToListAsync();

        // The inactive line belongs to an archived composition and must not drag that product in.
        snapshots.Should().ContainSingle();
        snapshots[0].ProductId.Should().Be(liveProductId);
    }

    [Fact]
    public async Task WorkRateVersionChange_CapturesCostThatWasInForceBeforeTheChange()
    {
        Guid productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        Component component = await SeedComponentAsync("Ткань", ComponentCategory.Material, pricePerUnit: 100m);
        await SeedBomLineAsync(productId, component.Id, quantity: 2m);

        WorkRate workRate = await SeedWorkRateAsync(dailyWage: 2000m, validFrom: _today.AddDays(-30));
        await SeedProductWorkRateAsync(productId, workRate.Id, assemblyRatePerDay: 8);

        // Baseline: material 2 * 100 = 200, labour 2000 / 8 = 250.
        CostBreakdown beforeChange = await CalculateAsync(productId);
        beforeChange.TotalCost.Should().Be(450m);

        CreateWorkRateVersionCommandHandler handler = new CreateWorkRateVersionCommandHandler(
            new WorkRateRepository(_context),
            _workRateVersionRepository,
            _productWorkRateRepository,
            _snapshotService);

        await handler.Handle(
            new CreateWorkRateVersionCommand
            {
                WorkRateId = workRate.Id,
                DailyWage = 4000m,
                ValidFrom = _today,
            },
            CancellationToken.None);

        await _context.SaveChangesAsync();

        // Labour doubles with the wage: 200 + 4000 / 8 = 700.
        CostBreakdown afterChange = await CalculateAsync(productId);
        afterChange.TotalCost.Should().Be(700m);

        List<ProductCostSnapshot> snapshots = await _context.ProductCostSnapshots
            .Where(snapshot => snapshot.ProductId == productId)
            .ToListAsync();

        // The captured figure is the one in force *before* the wage change.
        snapshots.Should().ContainSingle();
        snapshots[0].TotalCost.Should().Be(450m);
        snapshots[0].LaborCost.Should().Be(250m);
        snapshots[0].TriggerReason.Should().Be("WorkRateChanged");
    }

    [Fact]
    public async Task WorkRateChange_IgnoresProductsWhoseProductWorkRateIsInactive()
    {
        Guid workRateId = Guid.NewGuid();

        _context.WorkRates.Add(new WorkRate
        {
            Id = workRateId,
            Name = "Базовая ставка",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        // The wage lives on the version row now; the parent carries descriptive data only.
        _context.WorkRateVersions.Add(new WorkRateVersion
        {
            Id = Guid.NewGuid(),
            WorkRateId = workRateId,
            DailyWage = 2000m,
            ValidFrom = _today.AddDays(-30),
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        Guid liveProductId = Guid.NewGuid();
        Guid archivedProductId = Guid.NewGuid();

        _context.ProductWorkRates.Add(new ProductWorkRate
        {
            Id = Guid.NewGuid(),
            ProductId = liveProductId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 8,
            ValidFrom = _today.AddDays(-30),
            Status = ProductWorkRateStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        _context.ProductWorkRates.Add(new ProductWorkRate
        {
            Id = Guid.NewGuid(),
            ProductId = archivedProductId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = 8,
            ValidFrom = _today.AddDays(-30),
            Status = ProductWorkRateStatus.Superseded,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await _context.SaveChangesAsync();

        IReadOnlyList<Guid> affectedProductIds = await _productWorkRateRepository
            .GetProductIdsByWorkRateIdAsync(workRateId, CancellationToken.None);

        affectedProductIds.Should().ContainSingle();
        affectedProductIds[0].Should().Be(liveProductId);
    }

    [Fact]
    public async Task ProductWorkRateSupersede_EffectiveCalculationUsesVersionForTheQueriedDate()
    {
        Guid productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        Component component = await SeedComponentAsync("Ткань", ComponentCategory.Material, pricePerUnit: 100m);
        await SeedBomLineAsync(productId, component.Id, quantity: 2m);

        WorkRate workRate = await SeedWorkRateAsync(dailyWage: 2000m, validFrom: _today.AddDays(-30));

        CreateProductWorkRateCommandHandler handler = new CreateProductWorkRateCommandHandler(
            _productWorkRateRepository,
            new WorkRateRepository(_context),
            _snapshotService);

        // First version: in force from -20 days, 8 units/day -> labour = 2000 / 8 = 250.
        await handler.Handle(
            new CreateProductWorkRateCommand
            {
                ProductId = productId,
                WorkRateId = workRate.Id,
                AssemblyRatePerDay = 8,
                ValidFrom = _today.AddDays(-20),
            },
            CancellationToken.None);

        await _context.SaveChangesAsync();

        // Second version supersedes the first: in force from -5 days, 10 units/day -> labour = 200.
        await handler.Handle(
            new CreateProductWorkRateCommand
            {
                ProductId = productId,
                WorkRateId = workRate.Id,
                AssemblyRatePerDay = 10,
                ValidFrom = _today.AddDays(-5),
            },
            CancellationToken.None);

        await _context.SaveChangesAsync();

        List<ProductWorkRate> rates = await _context.ProductWorkRates
            .Where(r => r.ProductId == productId)
            .ToListAsync();

        rates.Should().HaveCount(2);
        rates.Count(r => r.Status == ProductWorkRateStatus.Active).Should().Be(1);

        ProductCostCalculator calculator = new ProductCostCalculator(
            _bomLineRepository,
            _componentPriceRepository,
            _productWorkRateRepository,
            _workRateVersionRepository,
            _directCostRepository);

        // Before the second version's ValidFrom: the first version is still the effective one,
        // even though it has since been deactivated by the supersede.
        CostBreakdown beforeSecondVersion = await calculator.CalculateAsync(
            productId, _today.AddDays(-10), CancellationToken.None);
        beforeSecondVersion.TotalCost.Should().Be(450m); // 2 * 100 material + 250 labour
        beforeSecondVersion.LaborCost.Should().Be(250m);

        // On the second version's ValidFrom: the new version becomes effective.
        CostBreakdown onSecondVersion = await calculator.CalculateAsync(
            productId, _today.AddDays(-5), CancellationToken.None);
        onSecondVersion.TotalCost.Should().Be(400m); // 2 * 100 material + 200 labour
        onSecondVersion.LaborCost.Should().Be(200m);
    }

    private async Task<WorkRate> SeedWorkRateAsync(decimal dailyWage, DateOnly validFrom)
    {
        WorkRate workRate = new WorkRate
        {
            Id = Guid.NewGuid(),
            Name = "Базовая ставка",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        _context.WorkRates.Add(workRate);

        _context.WorkRateVersions.Add(new WorkRateVersion
        {
            Id = Guid.NewGuid(),
            WorkRateId = workRate.Id,
            DailyWage = dailyWage,
            ValidFrom = validFrom,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await _context.SaveChangesAsync();

        return workRate;
    }

    private async Task<ProductWorkRate> SeedProductWorkRateAsync(
        Guid productId,
        Guid workRateId,
        int assemblyRatePerDay)
    {
        ProductWorkRate productWorkRate = new ProductWorkRate
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            WorkRateId = workRateId,
            AssemblyRatePerDay = assemblyRatePerDay,
            ValidFrom = _today.AddDays(-30),
            Status = ProductWorkRateStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        _context.ProductWorkRates.Add(productWorkRate);
        await _context.SaveChangesAsync();

        return productWorkRate;
    }

    private async Task<CostBreakdown> CalculateAsync(Guid productId)
    {
        ProductCostCalculator calculator = new ProductCostCalculator(
            _bomLineRepository,
            _componentPriceRepository,
            _productWorkRateRepository,
            _workRateVersionRepository,
            _directCostRepository);

        return await calculator.CalculateAsync(productId, _today, CancellationToken.None);
    }

    /// <summary>
    /// Persists the product immediately. The calculator and the snapshot service read through
    /// LINQ queries, which see only rows that reached the store, so seeding without a commit
    /// silently produces an empty composition.
    /// </summary>
    private async Task<Product> SeedProductAsync(Guid productId)
    {
        Product product = new Product
        {
            Id = productId,
            Code = "C-" + productId.ToString("N").Substring(0, 8),
            Sku = "SKU-" + productId.ToString("N").Substring(0, 8),
            Name = "Товар " + productId.ToString("N").Substring(0, 8),
            CreatedAt = DateTimeOffset.UtcNow,
        };

        _context.Products.Add(product);
        await _context.SaveChangesAsync();

        return product;
    }

    [Fact]
    public async Task DirectCostInForce_SnapshotCarriesTheFigureAndNoBuckets()
    {
        Guid productId = Guid.NewGuid();
        await SeedProductAsync(productId);

        _context.ProductDirectCosts.Add(new ProductDirectCost
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            AmountPerUnit = 900m,
            ValidFrom = _today.AddDays(-3),
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await _context.SaveChangesAsync();

        CostBreakdown breakdown = await CalculateAsync(productId);
        breakdown.Basis.Should().Be(CostBasis.DirectCost);
        breakdown.TotalCost.Should().Be(900m);

        await _snapshotService.CaptureBeforeChangeAsync(new[] { productId }, "CostBasisChanged", CancellationToken.None);
        await _context.SaveChangesAsync();

        ProductCostSnapshot snapshot = await _context.ProductCostSnapshots
            .SingleAsync(item => item.ProductId == productId);

        snapshot.TriggerReason.Should().Be("CostBasisChanged");
        snapshot.TotalCost.Should().Be(900m);
        snapshot.DirectCost.Should().Be(900m);
        snapshot.MaterialCost.Should().Be(0m);
        snapshot.LaborCost.Should().Be(0m);
        snapshot.IsComplete.Should().BeTrue();
    }

    private async Task<Component> SeedComponentAsync(string name, ComponentCategory category, decimal pricePerUnit)
    {
        Component component = new Component
        {
            Id = Guid.NewGuid(),
            Name = name,
            Unit = Unit.Kg,
            Category = category,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        _context.Components.Add(component);

        _context.ComponentPrices.Add(new ComponentPrice
        {
            Id = Guid.NewGuid(),
            ComponentId = component.Id,
            PricePerUnit = pricePerUnit,
            ValidFrom = _today.AddDays(-30),
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await _context.SaveChangesAsync();

        return component;
    }

    private async Task<BomLine> SeedBomLineAsync(Guid productId, Guid componentId, decimal quantity, DateOnly? validTo = null)
    {
        BomLine line = new BomLine
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            ComponentId = componentId,
            Quantity = quantity,
            ValidFrom = _today.AddDays(-30),
            ValidTo = validTo,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        _context.BomLines.Add(line);
        await _context.SaveChangesAsync();

        return line;
    }
}
