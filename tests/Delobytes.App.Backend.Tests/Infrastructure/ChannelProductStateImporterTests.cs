using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Products;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Contracts.Catalog;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Infrastructure;

/// <summary>
/// Covers <see cref="ChannelProductStateImporter"/>: the state pass updates existing links only,
/// never creates products or changes card content, and reports counters to the run aggregator
/// through the shared batch-completed event.
/// </summary>
public class ChannelProductStateImporterTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _channelId = Guid.NewGuid();
    private readonly Guid _jobRunId = Guid.NewGuid();

    [Fact]
    public async Task ImportAsync_ExistingLink_AppliesArchivedStateWithoutTouchingProduct()
    {
        string databaseName = Guid.NewGuid().ToString();
        using CatalogDbContext context = BuildContext(databaseName);
        await CreateChannelAsync(context);

        Product product = new Product
        {
            Id = Guid.NewGuid(),
            Code = "P-1",
            Sku = "SKU-1",
            Name = "Catalogue name",
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        };

        ChannelProduct link = new ChannelProduct
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            ChannelId = _channelId,
            ExternalProductId = "123456",
            IsActive = false,
            Status = ChannelProductStatus.Unknown,
            LastSyncedAt = DateTimeOffset.UtcNow.AddDays(-2),
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-2),
        };

        product.ChannelProducts.Add(link);
        await context.Products.AddAsync(product);
        await context.SaveChangesAsync();

        List<ProductBatchImportCompletedEvent> published = new List<ProductBatchImportCompletedEvent>();
        ChannelProductStateImporter importer = BuildImporter(context, published);

        await importer.ImportAsync(
            new ProductStateBatchRequestedEvent
            {
                JobRunId = _jobRunId,
                ChannelId = _channelId,
                States = new List<ChannelProductState>
                {
                    new ChannelProductState
                    {
                        ExternalProductId = "123456",
                        Status = ChannelProductStatus.Archived,
                        ExternalStatus = "ARCHIVED",
                    },
                },
            },
            CancellationToken.None);

        ChannelProduct stored = await context.ChannelProducts
            .IgnoreQueryFilters()
            .SingleAsync(cp => cp.Id == link.Id);

        stored.IsActive.Should().BeTrue("an archived card still exists in the channel");
        stored.Status.Should().Be(ChannelProductStatus.Archived);
        stored.ExternalStatus.Should().Be("ARCHIVED");
        stored.LastSyncedAt.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(-1));
        stored.UpdatedAt.Should().NotBeNull();

        Product? storedProduct = await context.Products
            .IgnoreQueryFilters()
            .SingleAsync(p => p.Id == product.Id);
        storedProduct.Name.Should().Be("Catalogue name");

        ProductBatchImportCompletedEvent completed = published.Should().ContainSingle().Subject;
        completed.RecordsUpdated.Should().Be(1);
        completed.RecordsSkipped.Should().Be(0);
        completed.RecordsCreated.Should().Be(0);
        completed.IsLastBatch.Should().BeFalse();
    }

    [Fact]
    public async Task ImportAsync_TrashedState_ReactivatesLinkDeactivatedByEarlierReconciliation()
    {
        string databaseName = Guid.NewGuid().ToString();
        using CatalogDbContext context = BuildContext(databaseName);
        await CreateChannelAsync(context);

        Product product = new Product
        {
            Id = Guid.NewGuid(),
            Code = "P-2",
            Sku = "SKU-2",
            Name = "Catalogue name",
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        };

        ChannelProduct link = new ChannelProduct
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            ChannelId = _channelId,
            ExternalProductId = "654321",
            IsActive = false,
            Status = ChannelProductStatus.Unknown,
            LastSyncedAt = DateTimeOffset.UtcNow.AddDays(-3),
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-3),
        };

        product.ChannelProducts.Add(link);
        await context.Products.AddAsync(product);
        await context.SaveChangesAsync();

        List<ProductBatchImportCompletedEvent> published = new List<ProductBatchImportCompletedEvent>();
        ChannelProductStateImporter importer = BuildImporter(context, published);

        await importer.ImportAsync(
            new ProductStateBatchRequestedEvent
            {
                JobRunId = _jobRunId,
                ChannelId = _channelId,
                States = new List<ChannelProductState>
                {
                    new ChannelProductState
                    {
                        ExternalProductId = "654321",
                        Status = ChannelProductStatus.Trashed,
                        ExternalStatus = "trash",
                    },
                },
            },
            CancellationToken.None);

        ChannelProduct stored = await context.ChannelProducts
            .IgnoreQueryFilters()
            .SingleAsync(cp => cp.Id == link.Id);

        stored.IsActive.Should().BeTrue("a trashed card still exists in the channel");
        stored.Status.Should().Be(ChannelProductStatus.Trashed);
        stored.ExternalStatus.Should().Be("trash");
        stored.LastSyncedAt.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(-1));

        ProductBatchImportCompletedEvent completed = published.Should().ContainSingle().Subject;
        completed.RecordsUpdated.Should().Be(1);
    }

    [Fact]
    public async Task ImportAsync_UnknownCard_IsSkippedAndCreatesNothing()
    {
        string databaseName = Guid.NewGuid().ToString();
        using CatalogDbContext context = BuildContext(databaseName);
        await CreateChannelAsync(context);

        List<ProductBatchImportCompletedEvent> published = new List<ProductBatchImportCompletedEvent>();
        ChannelProductStateImporter importer = BuildImporter(context, published);

        await importer.ImportAsync(
            new ProductStateBatchRequestedEvent
            {
                JobRunId = _jobRunId,
                ChannelId = _channelId,
                States = new List<ChannelProductState>
                {
                    new ChannelProductState
                    {
                        ExternalProductId = "999999",
                        Status = ChannelProductStatus.Archived,
                        ExternalStatus = "ARCHIVED",
                    },
                },
            },
            CancellationToken.None);

        (await context.Products.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await context.ChannelProducts.IgnoreQueryFilters().CountAsync()).Should().Be(0);

        ProductBatchImportCompletedEvent completed = published.Should().ContainSingle().Subject;
        completed.RecordsProcessed.Should().Be(1);
        completed.RecordsSkipped.Should().Be(1);
        completed.RecordsCreated.Should().Be(0);
        completed.RecordsUpdated.Should().Be(0);
    }

    private ChannelProductStateImporter BuildImporter(
        CatalogDbContext context,
        List<ProductBatchImportCompletedEvent> published)
    {
        Mock<IEventPublisher> publisher = new Mock<IEventPublisher>();
        publisher
            .Setup(p => p.PublishAsync(It.IsAny<ProductBatchImportCompletedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<ProductBatchImportCompletedEvent, CancellationToken>((e, _) => published.Add(e))
            .Returns(Task.CompletedTask);

        return new ChannelProductStateImporter(
            new ChannelProductRepository(context),
            publisher.Object,
            NullLogger<ChannelProductStateImporter>.Instance,
            TimeProvider.System);
    }

    private CatalogDbContext BuildContext(string databaseName)
    {
        DbContextOptions<CatalogDbContext> options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;

        Mock<ITenantContext> tenantContextMock = new Mock<ITenantContext>();
        tenantContextMock.Setup(tc => tc.TenantId).Returns(_tenantId);

        return new CatalogDbContext(options, tenantContextMock.Object);
    }

    private async Task CreateChannelAsync(CatalogDbContext context)
    {
        await context.Channels.AddAsync(new Channel
        {
            Id = _channelId,
            Name = "Ozon",
            Code = "ozon",
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await context.SaveChangesAsync();
    }
}
