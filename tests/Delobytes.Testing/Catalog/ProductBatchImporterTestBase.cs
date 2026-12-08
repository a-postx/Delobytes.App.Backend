using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Numbering;
using Delobytes.App.Backend.Catalog.Application.Products;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Integrations.Contracts.Events;
using Delobytes.App.Backend.Integrations.Contracts.Models;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;

namespace Delobytes.Testing.Catalog;

/// <summary>
/// Fixture shared by the product-import suites. It owns the tenant/channel/connection/job
/// identifiers, the in-memory catalog context, the importer composition and the batch message, so
/// five suites stop carrying byte-identical copies of them.
/// </summary>
public abstract class ProductBatchImporterTestBase
{
    protected readonly Guid _tenantId = Guid.NewGuid();
    protected readonly Guid _channelId = Guid.NewGuid();
    protected readonly Guid _connectionId = Guid.NewGuid();
    protected readonly Guid _jobRunId = Guid.NewGuid();
    protected readonly string _databaseName = Guid.NewGuid().ToString();

    protected CatalogDbContext BuildContext(string? databaseName = null)
    {
        DbContextOptions<CatalogDbContext> options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase(databaseName ?? _databaseName)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        Mock<ITenantContext> tenantContextMock = new Mock<ITenantContext>();
        tenantContextMock.Setup(context => context.TenantId).Returns(_tenantId);

        return new CatalogDbContext(options, tenantContextMock.Object);
    }

    protected static ProductBatchImporter BuildImporter(
        IProductImportStore store,
        IProductPhotoService photoService,
        IPublishEndpoint publishEndpoint)
    {
        return ProductImportComposition.Build(store, photoService, publishEndpoint);
    }

    protected ProductBatchImporter BuildImporter(CatalogDbContext context, IPublishEndpoint publishEndpoint)
    {
        return ProductImportComposition.Build(
            new ProductImportStore(context),
            BuildPhotoServiceMock().Object,
            publishEndpoint);
    }

    protected ProductBatchImporter BuildImporter(
        CatalogDbContext context,
        IPublishEndpoint publishEndpoint,
        INumberingSchemeProvider? numberingSchemes,
        INumberAllocator? numberAllocator)
    {
        return ProductImportComposition.Build(
            new ProductImportStore(context),
            BuildPhotoServiceMock().Object,
            publishEndpoint,
            numberingSchemes,
            numberAllocator);
    }

    protected ProductBatchImporter BuildImporter(
        CatalogDbContext context,
        IPublishEndpoint publishEndpoint,
        INumberAllocator numberAllocator)
    {
        return BuildImporter(context, publishEndpoint, null, numberAllocator);
    }

    protected ProductBatchImporter BuildImporter(
        CatalogDbContext context,
        IPublishEndpoint publishEndpoint,
        IProductPhotoService photoService)
    {
        return ProductImportComposition.Build(
            new ProductImportStore(context),
            photoService,
            publishEndpoint);
    }

    protected ProductBatchImporter BuildImporter(
        CatalogDbContext context,
        IPublishEndpoint publishEndpoint,
        Mock<IProductPhotoService> photoService)
    {
        return BuildImporter(context, publishEndpoint, photoService.Object);
    }

    protected static Mock<IProductPhotoService> BuildPhotoServiceMock()
    {
        Mock<IProductPhotoService> photoServiceMock = new Mock<IProductPhotoService>();
        photoServiceMock
            .Setup(service => service.ImportCanonicalPhotosAsync(
                It.IsAny<Product>(),
                It.IsAny<IReadOnlyList<MarketplacePhotoSource>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProductPhotoImportResult());
        photoServiceMock
            .Setup(service => service.SyncChannelPhotosAsync(
                It.IsAny<ChannelProduct>(),
                It.IsAny<IReadOnlyList<MarketplacePhotoSource>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProductPhotoImportResult());

        return photoServiceMock;
    }

    protected static Channel BuildChannel(Guid channelId, string name = "Wildberries")
    {
        return new Channel
        {
            Id = channelId,
            Name = name,
            Code = name == "Wildberries" ? ChannelCodes.Wildberries : ChannelCodes.Ozon,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    protected async Task CreateChannelAsync(CatalogDbContext context)
    {
        await context.Channels.AddAsync(BuildChannel(_channelId));

        await context.SaveChangesAsync();
    }

    protected async Task SeedChannelAsync(string? databaseName = null, Guid? channelId = null, string name = "Wildberries")
    {
        using CatalogDbContext context = BuildContext(databaseName);

        await context.Channels.AddAsync(new Channel
        {
            Id = channelId ?? _channelId,
            Name = name,
            Code = name == "Wildberries" ? ChannelCodes.Wildberries : ChannelCodes.Ozon,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        await context.SaveChangesAsync();
    }

    protected ProductBatchImportRequestedEvent BuildMessage(ChannelProductCard card, bool isLastBatch = false)
    {
        return BuildMessage(new[] { card }, _channelId, isLastBatch);
    }

    protected ProductBatchImportRequestedEvent BuildMessage(ChannelProductCard card, Guid channelId)
    {
        return BuildMessage(new[] { card }, channelId);
    }

    protected ProductBatchImportRequestedEvent BuildMessage(
        IReadOnlyList<ChannelProductCard> cards,
        Guid channelId,
        bool isLastBatch = false)
    {
        return new ProductBatchImportRequestedEvent
        {
            JobRunId = _jobRunId,
            ConnectionId = _connectionId,
            ChannelId = channelId,
            Cards = cards.ToList(),
            IsLastBatch = isLastBatch,
        };
    }

    protected ProductBatchImportRequestedEvent BuildBatchMessage(params ChannelProductCard[] cards)
    {
        return BuildMessage(cards, _channelId);
    }
}
