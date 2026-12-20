using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Options;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.BackgroundServices;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Storage;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.BackgroundServices;

/// <summary>
/// Tests <see cref="ProductPhotoGarbageCollector"/>: only <c>Removed</c> rows past the retention
/// period may be deleted, a blob shared with a live row must survive, and one failing tenant must
/// not stall the sweep of the others.
/// </summary>
[Collection("BackgroundServices")]
public class ProductPhotoGarbageCollectorTests : IDisposable
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherTenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private const int TenantPageSize = 3;

    private readonly SqliteConnection _connection;
    private readonly MessageTenantContext _tenantContext;
    private readonly Mock<IObjectStorage> _storageMock;
    private readonly Mock<ITenantDirectory> _tenantDirectoryMock;
    private readonly ServiceProvider _provider;
    private readonly ProductPhotoGarbageCollector _collector;

    public ProductPhotoGarbageCollectorTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _tenantContext = new MessageTenantContext();
        _storageMock = new Mock<IObjectStorage>();
        _tenantDirectoryMock = new Mock<ITenantDirectory>();

        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { TenantId });

        ServiceCollection services = new ServiceCollection();

        services.AddSingleton<ITenantContext>(_tenantContext);
        services.AddSingleton<ITenantContextSetter>(_tenantContext);
        services.AddSingleton(_tenantContext);
        services.AddSingleton(_storageMock.Object);
        services.AddScoped(_ => _tenantDirectoryMock.Object);
        services.AddSingleton<DbContextOptions<CatalogDbContext>>(
            new DbContextOptionsBuilder<CatalogDbContext>()
                .UseSqlite(_connection)
                .Options);
        services.AddScoped<CatalogDbContext>(provider => new SqliteCatalogDbContext(
            provider.GetRequiredService<DbContextOptions<CatalogDbContext>>(),
            provider.GetRequiredService<ITenantContext>()));

        _provider = services.BuildServiceProvider();

        using (IServiceScope schemaScope = _provider.CreateScope())
        {
            schemaScope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.EnsureCreated();
        }

        _collector = new ProductPhotoGarbageCollector(
            _provider.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new ProductPhotoRetentionOptions { RetentionDays = 30, IntervalHours = 24, TenantPageSize = TenantPageSize }),
            NullLogger<ProductPhotoGarbageCollector>.Instance,
            TimeProvider.System);
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task Cleanup_RemovedRowPastRetention_IsDeletedWithItsBlob()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, "product-photos/expired.webp", now.AddDays(-40));

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(1);
        result.DeletedBlobs.Should().Be(1);
        result.FailedTenants.Should().Be(0);

        _storageMock.Verify(
            s => s.DeleteManyAsync(
                StorageArea.ProductPhotos,
                It.Is<IReadOnlyCollection<string>>(keys => keys.Count == 1 && keys.Contains("product-photos/expired.webp")),
                It.IsAny<CancellationToken>()),
            Times.Once);

        List<ProductPhoto> remaining = await ReadAllPhotosAsync();
        remaining.Should().BeEmpty();
    }

    [Fact]
    public async Task Cleanup_RemovedRowWithinRetention_IsKept()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, "product-photos/recent.webp", now.AddDays(-5));

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(0);
        result.DeletedBlobs.Should().Be(0);

        VerifyNoBlobDeleted();

        List<ProductPhoto> remaining = await ReadAllPhotosAsync();
        remaining.Should().ContainSingle()
            .Which.Status.Should().Be(ProductPhotoStatus.Removed);
    }

    [Fact]
    public async Task Cleanup_RemovedRowWithoutRemovedAt_IsNeverTouched()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, "product-photos/undated.webp", null);

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(0);
        VerifyNoBlobDeleted();

        (await ReadAllPhotosAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Cleanup_LiveRowsAreNeverDeletedOrCollected()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Uploaded, "product-photos/live.webp", null);
        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Failed, "product-photos/failed.webp", null);
        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Pending, "product-photos/pending.webp", null);

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(0);
        VerifyNoBlobDeleted();

        List<ProductPhoto> remaining = await ReadAllPhotosAsync();
        remaining.Should().HaveCount(3);
        remaining.Should().NotContain(p => p.Status == ProductPhotoStatus.Removed);
    }

    [Fact]
    public async Task Cleanup_ExpiredRowWhoseBlobIsStillReferencedByLiveRow_DeletesTheRowButKeepsTheBlob()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string sharedKey = "product-photos/shared.webp";

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Uploaded, sharedKey, null);
        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, sharedKey, now.AddDays(-60));

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(1);
        result.DeletedBlobs.Should().Be(0);

        VerifyNoBlobDeleted();

        List<ProductPhoto> remaining = await ReadAllPhotosAsync();
        remaining.Should().ContainSingle();
        remaining.Single().Status.Should().Be(ProductPhotoStatus.Uploaded);
        remaining.Single().StorageKey.Should().Be(sharedKey);
    }

    [Fact]
    public async Task Cleanup_TwoExpiredRowsSharingOneBlob_DeleteTheBlobOnce()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string sharedKey = "product-photos/shared-by-two-removed.webp";

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, sharedKey, now.AddDays(-45));
        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, sharedKey, now.AddDays(-45));

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(2);
        result.DeletedBlobs.Should().Be(1);

        _storageMock.Verify(
            s => s.DeleteManyAsync(
                StorageArea.ProductPhotos,
                It.Is<IReadOnlyCollection<string>>(keys => keys.Count == 1 && keys.Contains(sharedKey)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Cleanup_WhenTenantPageIsFull_WalksTheNextPageAndCleansIt()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        int pageSize = TenantPageSize;

        List<Guid> firstPage = Enumerable.Range(0, pageSize - 1)
            .Select(_ => Guid.NewGuid())
            .ToList();
        firstPage.Add(TenantId);

        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(null, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(firstPage);
        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(TenantId, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { OtherTenantId });

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, "product-photos/first-page.webp", now.AddDays(-40));
        await SeedPhotoAsync(OtherTenantId, ProductPhotoStatus.Removed, "product-photos/second-page.webp", now.AddDays(-40));

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(2);
        result.DeletedBlobs.Should().Be(2);
        result.FailedTenants.Should().Be(0);
    }

    [Fact]
    public async Task Cleanup_FailingTenant_IsCountedAndDoesNotStopTheOthers()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { TenantId, OtherTenantId });

        _storageMock
            .Setup(s => s.DeleteManyAsync(
                It.IsAny<StorageArea>(),
                It.Is<IReadOnlyCollection<string>>(keys => keys.Contains("product-photos/broken.webp")),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ObjectStorageException("bucket unavailable"));

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, "product-photos/broken.webp", now.AddDays(-40));
        await SeedPhotoAsync(OtherTenantId, ProductPhotoStatus.Removed, "product-photos/healthy.webp", now.AddDays(-40));

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.FailedTenants.Should().Be(1);
        result.DeletedPhotos.Should().Be(1);
        result.DeletedBlobs.Should().Be(1);

        List<ProductPhoto> remaining = await ReadAllPhotosAsync();
        remaining.Should().ContainSingle()
            .Which.StorageKey.Should().Be("product-photos/broken.webp");
    }

    [Fact]
    public async Task Cleanup_WithNoActiveTenants_DoesNothing()
    {
        _tenantDirectoryMock
            .Setup(r => r.GetActiveTenantIdsAsync(It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid>());

        DateTimeOffset now = DateTimeOffset.UtcNow;
        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, "product-photos/expired.webp", now.AddDays(-40));

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(0);
        result.DeletedBlobs.Should().Be(0);
        result.FailedTenants.Should().Be(0);

        VerifyNoBlobDeleted();
        (await ReadAllPhotosAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Cleanup_BlobReferencedOnlyByALiveChannelPhoto_Survives()
    {
        // Blobs are shared by the canonical and the channel tables, so the liveness check must
        // read both: sweeping on the canonical table alone would blank a live channel gallery.
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string sharedKey = "product-photos/channel-only.webp";

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, sharedKey, now.AddDays(-40));
        await SeedChannelPhotoAsync(TenantId, ProductPhotoStatus.Uploaded, sharedKey, null);

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(1);
        result.DeletedBlobs.Should().Be(0);

        VerifyNoBlobDeleted();

        (await ReadAllPhotosAsync()).Should().BeEmpty();
        (await ReadAllChannelPhotosAsync()).Should().ContainSingle()
            .Which.Status.Should().Be(ProductPhotoStatus.Uploaded);
    }

    [Fact]
    public async Task Cleanup_BlobReferencedByNoLiveRow_IsDeleted()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string key = "product-photos/orphan-channel.webp";

        await SeedChannelPhotoAsync(TenantId, ProductPhotoStatus.Removed, key, now.AddDays(-40));

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(1, "an expired channel row is swept like a canonical one");
        result.DeletedBlobs.Should().Be(1);

        _storageMock.Verify(
            s => s.DeleteManyAsync(
                StorageArea.ProductPhotos,
                It.Is<IReadOnlyCollection<string>>(keys => keys.Count == 1 && keys.Contains(key)),
                It.IsAny<CancellationToken>()),
            Times.Once);

        (await ReadAllChannelPhotosAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Cleanup_RemovedCanonicalAndLiveChannelRows_KeepTheSharedBlob()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string sharedKey = "product-photos/shared-with-channel.webp";

        await SeedPhotoAsync(TenantId, ProductPhotoStatus.Removed, sharedKey, now.AddDays(-60));
        await SeedChannelPhotoAsync(TenantId, ProductPhotoStatus.Uploaded, sharedKey, null);

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(1);
        result.DeletedBlobs.Should().Be(0);
        VerifyNoBlobDeleted();

        (await ReadAllPhotosAsync()).Should().BeEmpty();
        (await ReadAllChannelPhotosAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Cleanup_MoreRowsThanBatchSize_SweepsInBatches()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await SeedExpiredPhotosAsync(TenantId, 501, now.AddDays(-40));

        ProductPhotoGcResult result = await _collector.CleanupAsync(now, CancellationToken.None);

        result.DeletedPhotos.Should().Be(501);
        result.DeletedBlobs.Should().Be(501);
        result.FailedTenants.Should().Be(0);
        _storageMock.Verify(
            s => s.DeleteManyAsync(
                StorageArea.ProductPhotos,
                It.IsAny<IReadOnlyCollection<string>>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        (await ReadAllPhotosAsync()).Should().BeEmpty();
    }

    private void VerifyNoBlobDeleted()
    {
        _storageMock.Verify(
            s => s.DeleteManyAsync(
                It.IsAny<StorageArea>(),
                It.IsAny<IReadOnlyCollection<string>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private async Task SeedPhotoAsync(
        Guid tenantId,
        ProductPhotoStatus status,
        string storageKey,
        DateTimeOffset? removedAt)
    {
        using IServiceScope scope = _provider.CreateScope();

        _tenantContext.SetTenantId(tenantId);

        try
        {
            CatalogDbContext context = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

            Product product = new Product
            {
                Id = Guid.NewGuid(),
                Code = "C-" + Guid.NewGuid().ToString("N")[..8],
                Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
                Name = "Test product",
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-100)
            };

            product.Photos.Add(new ProductPhoto
            {
                Id = Guid.NewGuid(),
                ProductId = product.Id,
                DisplayOrder = 1,
                SizeVariant = "thumbnail",
                StorageKey = storageKey,
                ContentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                OriginalFileName = "photo.webp",
                ContentType = "image/webp",
                SizeBytes = 64,
                Source = "Wildberries",
                ExternalId = "1_1_thumbnail",
                Status = status,
                RemovedAt = removedAt,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-100)
            });

            await context.Products.AddAsync(product);
            await context.SaveChangesAsync();
        }
        finally
        {
            _tenantContext.Clear();
        }
    }

    private async Task SeedExpiredPhotosAsync(Guid tenantId, int count, DateTimeOffset removedAt)
    {
        using IServiceScope scope = _provider.CreateScope();

        _tenantContext.SetTenantId(tenantId);

        try
        {
            CatalogDbContext context = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

            for (int i = 0; i < count; i++)
            {
                Product product = new Product
                {
                    Id = Guid.NewGuid(),
                    Code = "C-" + Guid.NewGuid().ToString("N")[..8],
                    Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
                    Name = "Test product",
                    CreatedAt = DateTimeOffset.UtcNow.AddDays(-100)
                };

                product.Photos.Add(new ProductPhoto
                {
                    Id = Guid.NewGuid(),
                    ProductId = product.Id,
                    DisplayOrder = 1,
                    SizeVariant = "thumbnail",
                    StorageKey = "product-photos/batch-" + i + ".webp",
                    ContentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                    OriginalFileName = "photo.webp",
                    ContentType = "image/webp",
                    SizeBytes = 64,
                    Source = "Wildberries",
                    ExternalId = "1_1_thumbnail",
                    Status = ProductPhotoStatus.Removed,
                    RemovedAt = removedAt,
                    CreatedAt = DateTimeOffset.UtcNow.AddDays(-100)
                });

                await context.Products.AddAsync(product);
            }

            await context.SaveChangesAsync();
        }
        finally
        {
            _tenantContext.Clear();
        }
    }

    private async Task SeedChannelPhotoAsync(
        Guid tenantId,
        ProductPhotoStatus status,
        string storageKey,
        DateTimeOffset? removedAt)
    {
        using IServiceScope scope = _provider.CreateScope();

        _tenantContext.SetTenantId(tenantId);

        try
        {
            CatalogDbContext context = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

            Channel channel = new Channel
            {
                Id = Guid.NewGuid(),
                Name = "Wildberries",
                Code = "wb-" + Guid.NewGuid().ToString("N")[..8],
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-100)
            };

            Product product = new Product
            {
                Id = Guid.NewGuid(),
                Code = "C-" + Guid.NewGuid().ToString("N")[..8],
                Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
                Name = "Test product",
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-100)
            };

            ChannelProduct channelProduct = new ChannelProduct
            {
                Id = Guid.NewGuid(),
                ProductId = product.Id,
                ChannelId = channel.Id,
                ExternalProductId = Guid.NewGuid().ToString("N"),
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-100)
            };

            channelProduct.Photos.Add(new ChannelProductPhoto
            {
                Id = Guid.NewGuid(),
                ChannelProductId = channelProduct.Id,
                ExternalId = "1_1_thumbnail",
                DisplayOrder = 1,
                SizeVariant = "thumbnail",
                StorageKey = storageKey,
                ContentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                ContentType = "image/webp",
                SizeBytes = 64,
                Source = "Wildberries",
                Status = status,
                RemovedAt = removedAt,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-100)
            });

            product.ChannelProducts.Add(channelProduct);

            await context.Channels.AddAsync(channel);
            await context.Products.AddAsync(product);
            await context.SaveChangesAsync();
        }
        finally
        {
            _tenantContext.Clear();
        }
    }

    private async Task<List<ChannelProductPhoto>> ReadAllChannelPhotosAsync()
    {
        using IServiceScope scope = _provider.CreateScope();

        CatalogDbContext context = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        return await context.ChannelProductPhotos
            .IgnoreQueryFilters()
            .ToListAsync();
    }

    private async Task<List<ProductPhoto>> ReadAllPhotosAsync()
    {
        using IServiceScope scope = _provider.CreateScope();

        CatalogDbContext context = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        return await context.ProductPhotos
            .IgnoreQueryFilters()
            .ToListAsync();
    }

    // PostgreSQL supplies xmin as a system column; SQLite needs a real column with a default, so
    // the test context maps RowVersion normally instead of as a database-generated xmin.
    private sealed class SqliteCatalogDbContext : CatalogDbContext
    {
        public SqliteCatalogDbContext(DbContextOptions<CatalogDbContext> options, ITenantContext tenantContext)
            : base(options, tenantContext)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
            {
                IMutableProperty? rowVersion = entityType.FindProperty("RowVersion");

                if (rowVersion != null)
                {
                    rowVersion.SetColumnName("RowVersion");
                    rowVersion.ValueGenerated = ValueGenerated.Never;
                }
            }
        }
    }
}
