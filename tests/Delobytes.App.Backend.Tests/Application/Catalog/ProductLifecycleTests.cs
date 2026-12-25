using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Delobytes.App.Backend.Catalog.Application.Commands.Products;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Stores;
using Delobytes.App.Backend.Catalog.Application.Queries.Products;
using Delobytes.App.Backend.Catalog.Application.Services;
using Delobytes.App.Backend.Catalog.Contracts.Events;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Catalog.Infrastructure.Messaging.Consumers;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Stores;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Sales.Application.Services;
using Delobytes.App.Backend.Sales.Contracts.Events;
using Delobytes.App.Backend.Sales.Domain.Entities;
using Delobytes.App.Backend.Sales.Domain.Enums;
using Delobytes.App.Backend.Sales.Infrastructure.Messaging;
using Delobytes.App.Backend.Sales.Infrastructure.Persistence;
using Delobytes.App.Backend.Sales.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog;

/// <summary>
/// Lifecycle tests for Products: archiving, restore, and the two-phase deletion flow
/// (RequestProductDeletionCommand -> ProductDeletionRequestedEvent -> orders check in Sales ->
/// ProductOrdersCheckCompletedEvent -> ProductDeletionService -> Deleted or DeletionFailed).
///
/// The cross-module steps are exercised against real DbContexts (InMemory) because the
/// contract between the Catalog and Sales modules is expressed in EF queries, not in
/// repository method signatures -- mocks at that seam would prove nothing.
/// </summary>
public class ProductLifecycleTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    // ---------------------------------------------------------------- command handlers

    [Fact]
    public async Task ArchiveProduct_SetsStatusAndTimestamp()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.Active);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        ArchiveProductCommandHandler handler = new ArchiveProductCommandHandler(repositoryMock.Object, TimeProvider.System);

        // Act
        await handler.Handle(
            new ArchiveProductCommand { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        product.Status.Should().Be(ProductStatus.Archived);
        product.ArchivedAt.Should().NotBeNull();
        product.ArchivedAt!.Value.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        // Archiving records the user's decision on the product only. IsActive reports whether the
        // card is still listed in the channel, which a catalogue-side archive does not change.
        product.ChannelProducts.Should().OnlyContain(
            cp => cp.IsActive,
            "the cards stay listed in the channel after the product is archived");

        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ArchiveProduct_AlreadyArchived_KeepsOriginalTimestamp()
    {
        // Arrange: a repeated archive is a no-op, not a state change.
        Product product = BuildProduct(ProductStatus.Archived);
        DateTimeOffset original = product.ArchivedAt!.Value;
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        ArchiveProductCommandHandler handler = new ArchiveProductCommandHandler(repositoryMock.Object, TimeProvider.System);

        // Act
        await handler.Handle(
            new ArchiveProductCommand { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        product.Status.Should().Be(ProductStatus.Archived);
        product.ArchivedAt.Should().Be(original);
    }

    [Fact]
    public async Task ArchiveProduct_AlreadyDeleted_ThrowsProductNotFound()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.Deleted);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        ArchiveProductCommandHandler handler = new ArchiveProductCommandHandler(repositoryMock.Object, TimeProvider.System);

        // Act
        Func<Task> act = () => handler.Handle(
            new ArchiveProductCommand { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
        product.Status.Should().Be(ProductStatus.Deleted);
        product.ArchivedAt.Should().BeNull();

        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RestoreProduct_FromArchived_SetsStatusToActive()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.Archived);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        RestoreProductCommandHandler handler = new RestoreProductCommandHandler(repositoryMock.Object);

        // Act
        await handler.Handle(
            new RestoreProductCommand { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        product.Status.Should().Be(ProductStatus.Active);
        product.ArchivedAt.Should().BeNull();

        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RestoreProduct_FromDeletionFailed_SetsStatusToActive()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.DeletionFailed);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        RestoreProductCommandHandler handler = new RestoreProductCommandHandler(repositoryMock.Object);

        // Act
        await handler.Handle(
            new RestoreProductCommand { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        product.Status.Should().Be(ProductStatus.Active);
        product.DeletionRequestedAt.Should().BeNull();
        product.ArchivedAt.Should().BeNull();
    }

    [Fact]
    public async Task RestoreProduct_FromDeleted_ThrowsProductNotRestorable()
    {
        // Arrange: soft-deleted products are terminal -- no restore path is defined for them.
        Product product = BuildProduct(ProductStatus.Deleted);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        RestoreProductCommandHandler handler = new RestoreProductCommandHandler(repositoryMock.Object);

        // Act
        Func<Task> act = () => handler.Handle(
            new RestoreProductCommand { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotRestorable);
        product.Status.Should().Be(ProductStatus.Deleted);
        product.DeletedAt.Should().NotBeNull();

        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RequestProductDeletion_WithoutChannelProducts_DeletesImmediately()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.Active, channelProductCount: 0);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        Mock<IEventPublisher> eventPublisherMock = new Mock<IEventPublisher>();
        RequestProductDeletionCommandHandler handler = BuildDeletionRequestHandler(repositoryMock, eventPublisherMock);

        // Act
        RequestProductDeletionResponse response = await handler.Handle(
            new RequestProductDeletionCommand { ProductId = product.Id },
            CancellationToken.None);

        // Assert: no cross-module check needed, so the product skips DeletionPending entirely.
        response.ProductId.Should().Be(product.Id);
        product.Status.Should().Be(ProductStatus.Deleted);
        product.DeletedAt.Should().NotBeNull();
        product.DeletionRequestedAt.Should().BeNull();

        eventPublisherMock.Verify(
            p => p.PublishAsync(It.IsAny<ProductDeletionRequestedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RequestProductDeletion_WithChannelProducts_SetsPendingStatus()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.Active, channelProductCount: 2);
        List<Guid> expectedChannelProductIds = product.ChannelProducts.Select(cp => cp.Id).ToList();
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        Mock<IEventPublisher> eventPublisherMock = new Mock<IEventPublisher>();
        RequestProductDeletionCommandHandler handler = BuildDeletionRequestHandler(repositoryMock, eventPublisherMock);

        // Act
        RequestProductDeletionResponse response = await handler.Handle(
            new RequestProductDeletionCommand { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        response.ProductId.Should().Be(product.Id);
        product.Status.Should().Be(ProductStatus.DeletionPending);
        product.DeletionRequestedAt.Should().NotBeNull();
        product.DeletedAt.Should().BeNull();

        eventPublisherMock.Verify(
            p => p.PublishAsync(
                It.Is<ProductDeletionRequestedEvent>(e =>
                    e.ProductId == product.Id &&
                    e.ChannelProductIds.Count == 2 &&
                    expectedChannelProductIds.All(id => e.ChannelProductIds.Contains(id))),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RequestProductDeletion_AlreadyPending_ThrowsDeletionAlreadyInProgress()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.DeletionPending);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        Mock<IEventPublisher> eventPublisherMock = new Mock<IEventPublisher>();
        RequestProductDeletionCommandHandler handler = BuildDeletionRequestHandler(repositoryMock, eventPublisherMock);

        // Act
        Func<Task> act = () => handler.Handle(
            new RequestProductDeletionCommand { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductDeletionAlreadyInProgress);
        eventPublisherMock.Verify(
            p => p.PublishAsync(It.IsAny<ProductDeletionRequestedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // ------------------------------------------------- cross-module deletion flow (Sales)

    [Fact]
    public async Task ProductDeletionRequestedConsumer_NoOrders_PublishesCheckCompleted()
    {
        // Arrange
        Guid productId = Guid.NewGuid();
        Mock<ITenantContext> tenantContextMock = BuildTenantContext();
        using SalesDbContext salesContext = BuildSalesContext(tenantContextMock);

        Mock<IPublishEndpoint> publishEndpointMock = new Mock<IPublishEndpoint>();
        ProductOrdersChecker consumer = new ProductOrdersChecker(
            new ProductOrdersRepository(salesContext),
            new MassTransitEventPublisher(publishEndpointMock.Object),
            Mock.Of<ILogger<ProductOrdersChecker>>(),
            TimeProvider.System);

        ProductDeletionRequestedEvent message = new ProductDeletionRequestedEvent
        {
            ProductId = productId,
            ChannelProductIds = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() },
            RequestedAt = DateTimeOffset.UtcNow,
        };

        // Act
        await consumer.ProcessAsync(message, CancellationToken.None);

        // Assert
        publishEndpointMock.Verify(
            p => p.Publish(
                It.Is<ProductOrdersCheckCompletedEvent>(e =>
                    e.ProductId == productId &&
                    e.HasOrders == false &&
                    e.OrderCount == 0),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProductDeletionRequestedConsumer_WithOrders_PublishesCheckCompletedWithCount()
    {
        // Arrange
        Guid requestedChannelProductId = Guid.NewGuid();
        Guid unrelatedChannelProductId = Guid.NewGuid();

        Mock<ITenantContext> tenantContextMock = BuildTenantContext();
        using SalesDbContext salesContext = BuildSalesContext(tenantContextMock);

        await SeedOrdersAsync(
            salesContext,
            BuildOrder(requestedChannelProductId),
            BuildOrder(requestedChannelProductId),
            BuildOrder(unrelatedChannelProductId));

        Mock<IPublishEndpoint> publishEndpointMock = new Mock<IPublishEndpoint>();
        ProductOrdersChecker consumer = new ProductOrdersChecker(
            new ProductOrdersRepository(salesContext),
            new MassTransitEventPublisher(publishEndpointMock.Object),
            Mock.Of<ILogger<ProductOrdersChecker>>(),
            TimeProvider.System);

        ProductDeletionRequestedEvent message = new ProductDeletionRequestedEvent
        {
            ProductId = Guid.NewGuid(),
            ChannelProductIds = new List<Guid> { requestedChannelProductId },
            RequestedAt = DateTimeOffset.UtcNow,
        };

        // Act
        await consumer.ProcessAsync(message, CancellationToken.None);

        // Assert: only orders of the requested channel products are counted.
        publishEndpointMock.Verify(
            p => p.Publish(
                It.Is<ProductOrdersCheckCompletedEvent>(e =>
                    e.HasOrders == true &&
                    e.OrderCount == 2),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProductDeletionFlow_NoOrders_EndsWithDeletedProduct()
    {
        // Arrange: full chain -- request deletion, check orders in Sales, complete deletion.
        Mock<ITenantContext> tenantContextMock = BuildTenantContext();
        using CatalogDbContext catalogContext = BuildCatalogContext(tenantContextMock);
        using SalesDbContext salesContext = BuildSalesContext(tenantContextMock);

        Product product = BuildProduct(ProductStatus.Active, channelProductCount: 3);
        catalogContext.Products.Add(product);
        await catalogContext.SaveChangesAsync();

        ProductRepository repository = new ProductRepository(catalogContext);

        Mock<IPublishEndpoint> publishEndpointMock = new Mock<IPublishEndpoint>();
        ProductOrdersChecker salesConsumer = new ProductOrdersChecker(
            new ProductOrdersRepository(salesContext),
            new MassTransitEventPublisher(publishEndpointMock.Object),
            Mock.Of<ILogger<ProductOrdersChecker>>(),
            TimeProvider.System);

        ProductDeletionService deletionService = BuildDeletionService(
            repository,
            new Mock<IEventPublisher>().Object,
            BuildPhotoServiceMock().Object);

        // The Sales consumer re-publishes onto a no-op endpoint: we drive the Catalog side explicitly.
        publishEndpointMock
            .Setup(p => p.Publish(It.IsAny<ProductOrdersCheckCompletedEvent>(), It.IsAny<CancellationToken>()))
            .Returns((ProductOrdersCheckCompletedEvent e, CancellationToken ct) =>
                deletionService.CompleteOrdersCheckAsync(e, ct));

        RequestProductDeletionCommandHandler requestHandler = new RequestProductDeletionCommandHandler(deletionService);

        // Act
        RequestProductDeletionResponse response = await requestHandler.Handle(
            new RequestProductDeletionCommand { ProductId = product.Id },
            CancellationToken.None);

        await salesConsumer.ProcessAsync(
            new ProductDeletionRequestedEvent
            {
                ProductId = product.Id,
                ChannelProductIds = product.ChannelProducts.Select(cp => cp.Id).ToList(),
                RequestedAt = DateTimeOffset.UtcNow,
            },
            CancellationToken.None);

        // Assert
        response.ProductId.Should().Be(product.Id);

        Product? reloaded = await repository.GetWithChannelProductsByIdAsync(product.Id, CancellationToken.None);
        reloaded.Should().NotBeNull();
        reloaded!.Status.Should().Be(ProductStatus.Deleted);
        reloaded.DeletedAt.Should().NotBeNull();
        reloaded.DeletionRequestedAt.Should().NotBeNull("the timestamp is kept as an audit trail of the request");
        reloaded.ChannelProducts.Should().OnlyContain(
            cp => cp.IsActive,
            "a soft product delete does not remove the card from the channel");
    }

    [Fact]
    public async Task ProductDeletionFlow_WithOrders_EndsWithDeletionFailedProduct()
    {
        // Arrange
        Mock<ITenantContext> tenantContextMock = BuildTenantContext();
        using CatalogDbContext catalogContext = BuildCatalogContext(tenantContextMock);
        using SalesDbContext salesContext = BuildSalesContext(tenantContextMock);

        Product product = BuildProduct(ProductStatus.Active, channelProductCount: 2);
        Guid orderedChannelProductId = product.ChannelProducts.First().Id;
        catalogContext.Products.Add(product);
        await catalogContext.SaveChangesAsync();

        await SeedOrdersAsync(salesContext, BuildOrder(orderedChannelProductId));

        ProductRepository repository = new ProductRepository(catalogContext);

        Mock<IPublishEndpoint> publishEndpointMock = new Mock<IPublishEndpoint>();

        ProductDeletionService deletionService = BuildDeletionService(
            repository,
            new Mock<IEventPublisher>().Object,
            BuildPhotoServiceMock().Object);

        publishEndpointMock
            .Setup(p => p.Publish(It.IsAny<ProductOrdersCheckCompletedEvent>(), It.IsAny<CancellationToken>()))
            .Returns((ProductOrdersCheckCompletedEvent e, CancellationToken ct) =>
                deletionService.CompleteOrdersCheckAsync(e, ct));

        ProductOrdersChecker salesConsumer = new ProductOrdersChecker(
            new ProductOrdersRepository(salesContext),
            new MassTransitEventPublisher(publishEndpointMock.Object),
            Mock.Of<ILogger<ProductOrdersChecker>>(),
            TimeProvider.System);

        RequestProductDeletionCommandHandler requestHandler = new RequestProductDeletionCommandHandler(deletionService);

        // Act
        await requestHandler.Handle(
            new RequestProductDeletionCommand { ProductId = product.Id },
            CancellationToken.None);

        await salesConsumer.ProcessAsync(
            new ProductDeletionRequestedEvent
            {
                ProductId = product.Id,
                ChannelProductIds = product.ChannelProducts.Select(cp => cp.Id).ToList(),
                RequestedAt = DateTimeOffset.UtcNow,
            },
            CancellationToken.None);

        // Assert
        Product? reloaded = await repository.GetWithChannelProductsByIdAsync(product.Id, CancellationToken.None);
        reloaded.Should().NotBeNull();
        reloaded!.Status.Should().Be(ProductStatus.DeletionFailed);
        reloaded.DeletedAt.Should().BeNull();
        reloaded.DeletionRequestedAt.Should().BeNull();
        reloaded.ChannelProducts.Should().OnlyContain(cp => cp.IsActive, "the product remains sellable after a failed deletion");
    }

    // ---------------------------------------------- ProductDeletionService.CompleteOrdersCheckAsync

    [Fact]
    public async Task ProductDeletionService_CompleteOrdersCheck_NoOrders_CompletesDelete()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.DeletionPending);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        ProductDeletionService service = BuildDeletionService(
            repositoryMock.Object,
            new Mock<IEventPublisher>().Object,
            BuildPhotoServiceMock().Object);

        ProductOrdersCheckCompletedEvent message = new ProductOrdersCheckCompletedEvent
        {
            ProductId = product.Id,
            HasOrders = false,
            OrderCount = 0,
            CheckedAt = DateTimeOffset.UtcNow,
        };

        // Act
        await service.CompleteOrdersCheckAsync(message, CancellationToken.None);

        // Assert
        product.Status.Should().Be(ProductStatus.Deleted);
        product.DeletedAt.Should().NotBeNull();
        product.ChannelProducts.Should().OnlyContain(
            cp => cp.IsActive,
            "a soft product delete does not remove the card from the channel");
        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProductDeletionService_CompleteOrdersCheck_WithOrders_CancelsDelete()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.DeletionPending);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        ProductDeletionService service = BuildDeletionService(
            repositoryMock.Object,
            new Mock<IEventPublisher>().Object,
            BuildPhotoServiceMock().Object);

        ProductOrdersCheckCompletedEvent message = new ProductOrdersCheckCompletedEvent
        {
            ProductId = product.Id,
            HasOrders = true,
            OrderCount = 5,
            CheckedAt = DateTimeOffset.UtcNow,
        };

        // Act
        await service.CompleteOrdersCheckAsync(message, CancellationToken.None);

        // Assert
        product.Status.Should().Be(ProductStatus.DeletionFailed);
        product.DeletionRequestedAt.Should().BeNull();
        product.DeletedAt.Should().BeNull();
        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProductDeletionService_CompleteOrdersCheck_ProductNotPending_IsIgnored()
    {
        // Arrange: a late or duplicated check result must not resurrect a deleted product.
        Product product = BuildProduct(ProductStatus.Active);
        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);
        ProductDeletionService service = BuildDeletionService(
            repositoryMock.Object,
            new Mock<IEventPublisher>().Object,
            BuildPhotoServiceMock().Object);

        ProductOrdersCheckCompletedEvent message = new ProductOrdersCheckCompletedEvent
        {
            ProductId = product.Id,
            HasOrders = false,
            OrderCount = 0,
            CheckedAt = DateTimeOffset.UtcNow,
        };

        // Act
        await service.CompleteOrdersCheckAsync(message, CancellationToken.None);

        // Assert
        product.Status.Should().Be(ProductStatus.Active);
        product.DeletedAt.Should().BeNull();
        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ProductDeletionService_CompleteOrdersCheck_UnknownProduct_DoesNotThrow()
    {
        // Arrange
        Mock<IProductRepository> repositoryMock = new Mock<IProductRepository>();
        repositoryMock
            .Setup(r => r.GetWithPhotosByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Product?)null);

        ProductDeletionService service = BuildDeletionService(
            repositoryMock.Object,
            new Mock<IEventPublisher>().Object,
            BuildPhotoServiceMock().Object);

        // Act
        Func<Task> act = () => service.CompleteOrdersCheckAsync(
            new ProductOrdersCheckCompletedEvent
            {
                ProductId = Guid.NewGuid(),
                HasOrders = false,
                OrderCount = 0,
                CheckedAt = DateTimeOffset.UtcNow,
            },
            CancellationToken.None);

        // Assert
        await act.Should().NotThrowAsync();
        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // -------------------------------------------------------------- queries / visibility

    [Fact]
    public async Task GetProducts_NoFilter_ReturnsAllStatuses()
    {
        // Arrange
        Mock<ITenantContext> tenantContextMock = BuildTenantContext();
        using CatalogDbContext catalogContext = BuildCatalogContext(tenantContextMock);

        catalogContext.Products.AddRange(
            BuildProduct(ProductStatus.Active, name: "Active A"),
            BuildProduct(ProductStatus.Active, name: "Active B"),
            BuildProduct(ProductStatus.Archived, name: "Archived"),
            BuildProduct(ProductStatus.DeletionPending, name: "Pending"),
            BuildProduct(ProductStatus.Deleted, name: "Deleted"));

        await catalogContext.SaveChangesAsync();

        ProductReadStore readStore = new ProductReadStore(catalogContext);
        GetProductsQueryHandler handler = new GetProductsQueryHandler(readStore, BuildPhotoServiceMock().Object);

        // Act
        GetProductsResponse response = await handler.Handle(new GetProductsQuery(), CancellationToken.None);

        // Assert: no status filter means the whole catalog -- the UI needs archived and
        // pending items to render correct per-status counters.
        response.Items.Should().HaveCount(5)
            .And.Contain(i => i.Status == ProductStatus.Active)
            .And.Contain(i => i.Status == ProductStatus.Archived)
            .And.Contain(i => i.Status == ProductStatus.DeletionPending)
            .And.Contain(i => i.Status == ProductStatus.Deleted);
    }

    [Fact]
    public async Task GetProducts_ActiveFilter_ReturnsOnlyActive()
    {
        // Arrange
        Mock<ITenantContext> tenantContextMock = BuildTenantContext();
        using CatalogDbContext catalogContext = BuildCatalogContext(tenantContextMock);

        catalogContext.Products.AddRange(
            BuildProduct(ProductStatus.Active, name: "Active A"),
            BuildProduct(ProductStatus.Active, name: "Active B"),
            BuildProduct(ProductStatus.Archived, name: "Archived"),
            BuildProduct(ProductStatus.DeletionPending, name: "Pending"),
            BuildProduct(ProductStatus.Deleted, name: "Deleted"));

        await catalogContext.SaveChangesAsync();

        ProductReadStore readStore = new ProductReadStore(catalogContext);
        GetProductsQueryHandler handler = new GetProductsQueryHandler(readStore, BuildPhotoServiceMock().Object);

        // Act
        GetProductsResponse response = await handler.Handle(
            new GetProductsQuery { Status = ProductStatus.Active },
            CancellationToken.None);

        // Assert
        response.Items.Should().HaveCount(2)
            .And.OnlyContain(i => i.Status == ProductStatus.Active)
            .And.OnlyContain(i => i.Name == "Active A" || i.Name == "Active B");
    }

    [Fact]
    public async Task GetProducts_ArchivedFilter_ReturnsOnlyArchived()
    {
        // Arrange
        Mock<ITenantContext> tenantContextMock = BuildTenantContext();
        using CatalogDbContext catalogContext = BuildCatalogContext(tenantContextMock);

        catalogContext.Products.AddRange(
            BuildProduct(ProductStatus.Active, name: "Active A"),
            BuildProduct(ProductStatus.Archived, name: "Archived A"),
            BuildProduct(ProductStatus.Archived, name: "Archived B"),
            BuildProduct(ProductStatus.Deleted, name: "Deleted"));

        await catalogContext.SaveChangesAsync();

        GetProductsQueryHandler handler = new GetProductsQueryHandler(new ProductReadStore(catalogContext), BuildPhotoServiceMock().Object);

        // Act
        GetProductsResponse response = await handler.Handle(
            new GetProductsQuery { Status = ProductStatus.Archived },
            CancellationToken.None);

        // Assert
        response.Items.Should().HaveCount(2).And.OnlyContain(i => i.Status == ProductStatus.Archived);
    }

    [Fact]
    public async Task GetProducts_OrderedByName()
    {
        // Arrange: the repository promises a stable name ordering, the UI relies on it.
        Mock<ITenantContext> tenantContextMock = BuildTenantContext();
        using CatalogDbContext catalogContext = BuildCatalogContext(tenantContextMock);

        catalogContext.Products.AddRange(
            BuildProduct(ProductStatus.Active, name: "Charlie"),
            BuildProduct(ProductStatus.Active, name: "Alpha"),
            BuildProduct(ProductStatus.Active, name: "Bravo"));

        await catalogContext.SaveChangesAsync();

        GetProductsQueryHandler handler = new GetProductsQueryHandler(new ProductReadStore(catalogContext), BuildPhotoServiceMock().Object);

        // Act
        GetProductsResponse response = await handler.Handle(new GetProductsQuery(), CancellationToken.None);

        // Assert
        response.Items.Select(i => i.Name).Should().ContainInOrder("Alpha", "Bravo", "Charlie");
    }

    [Fact]
    public async Task GetProductDeletionStatus_PendingProduct_ReturnsCorrectMessage()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.DeletionPending);

        Mock<IProductReadStore> repositoryMock = new Mock<IProductReadStore>();
        repositoryMock
            .Setup(r => r.GetDeletionStateAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ToDeletionState(product));

        GetProductDeletionStatusQueryHandler handler = new GetProductDeletionStatusQueryHandler(repositoryMock.Object);

        // Act
        GetProductDeletionStatusResponse response = await handler.Handle(
            new GetProductDeletionStatusQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        response.Status.Should().Be(ProductStatus.DeletionPending);
        response.StatusMessage.Should().Be("Deletion in progress, checking for orders...");
        response.DeletionRequestedAt.Should().Be(product.DeletionRequestedAt);
        response.DeletedAt.Should().BeNull();

        repositoryMock.Verify(
            r => r.GetProductCardAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetProductDeletionStatus_DeletionFailedProduct_ExplainsOrdersBlockedDeletion()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.DeletionFailed);

        Mock<IProductReadStore> repositoryMock = new Mock<IProductReadStore>();
        repositoryMock
            .Setup(r => r.GetDeletionStateAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ToDeletionState(product));

        GetProductDeletionStatusQueryHandler handler = new GetProductDeletionStatusQueryHandler(repositoryMock.Object);

        // Act
        GetProductDeletionStatusResponse response = await handler.Handle(
            new GetProductDeletionStatusQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        response.Status.Should().Be(ProductStatus.DeletionFailed);
        response.StatusMessage.Should().Be("Deletion failed: product has existing orders.");
    }

    [Fact]
    public async Task GetProductDeletionStatus_DeletedProduct_ReportsSuccess()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.Deleted);

        Mock<IProductReadStore> repositoryMock = new Mock<IProductReadStore>();
        repositoryMock
            .Setup(r => r.GetDeletionStateAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ToDeletionState(product));

        GetProductDeletionStatusQueryHandler handler = new GetProductDeletionStatusQueryHandler(repositoryMock.Object);

        // Act
        GetProductDeletionStatusResponse response = await handler.Handle(
            new GetProductDeletionStatusQuery { ProductId = product.Id },
            CancellationToken.None);

        // Assert
        response.StatusMessage.Should().Be("Product deleted successfully.");
        response.DeletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task GetProductDeletionStatus_UnknownProduct_ThrowsProductNotFound()
    {
        // Arrange
        Mock<IProductReadStore> repositoryMock = new Mock<IProductReadStore>();
        repositoryMock
            .Setup(r => r.GetDeletionStateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ProductDeletionState?)null);

        GetProductDeletionStatusQueryHandler handler = new GetProductDeletionStatusQueryHandler(repositoryMock.Object);

        // Act
        Func<Task> act = () => handler.Handle(
            new GetProductDeletionStatusQuery { ProductId = Guid.NewGuid() },
            CancellationToken.None);

        // Assert
        AppException exception = (await act.Should().ThrowAsync<AppException>()).Which;
        exception.Code.Should().Be(CatalogErrorCodes.ProductNotFound);
    }

    [Fact]
    public async Task ProductDeletionService_CompleteOrdersCheck_NoOrders_DeletesPhotoBlobsBeforeMarkingDeleted()
    {
        // Arrange
        Product product = BuildProduct(ProductStatus.DeletionPending);

        ProductPhoto photo1 = new ProductPhoto
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            StorageKey = "product-photos/t/p/1.webp",
            ExternalId = "123_1_thumbnail",
            SizeVariant = "thumbnail",
            DisplayOrder = 1,
            OriginalFileName = "1.webp",
            ContentType = "image/webp",
            Source = "Wildberries",
            Status = ProductPhotoStatus.Uploaded,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        };

        ProductPhoto photo2 = new ProductPhoto
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            StorageKey = "product-photos/t/p/2.webp",
            ExternalId = "123_1_large",
            SizeVariant = "large",
            DisplayOrder = 1,
            OriginalFileName = "2.webp",
            ContentType = "image/webp",
            Source = "Wildberries",
            Status = ProductPhotoStatus.Uploaded,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        };

        product.Photos.Add(photo1);
        product.Photos.Add(photo2);

        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);

        List<string> deletedPhotos = new List<string>();
        Mock<IProductPhotoService> photoServiceMock = new Mock<IProductPhotoService>();
        photoServiceMock
            .Setup(s => s.DeletePhotosAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<string>, CancellationToken>((keys, _) => deletedPhotos.AddRange(keys))
            .Returns(Task.CompletedTask);

        ProductDeletionService service = BuildDeletionService(
            repositoryMock.Object,
            new Mock<IEventPublisher>().Object,
            photoServiceMock.Object);

        // Act
        await service.CompleteOrdersCheckAsync(
            new ProductOrdersCheckCompletedEvent
            {
                ProductId = product.Id,
                HasOrders = false,
                OrderCount = 0,
                CheckedAt = DateTimeOffset.UtcNow,
            },
            CancellationToken.None);

        // Assert: both blobs were passed to the storage delete call
        photoServiceMock.Verify(
            s => s.DeletePhotosAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()),
            Times.Once);

        deletedPhotos.Should().HaveCount(2);
        deletedPhotos.Should().Contain(photo1.StorageKey);
        deletedPhotos.Should().Contain(photo2.StorageKey);

        // Product is still marked deleted regardless
        product.Status.Should().Be(ProductStatus.Deleted);
        product.DeletedAt.Should().NotBeNull();
        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ProductDeletionService_CompleteOrdersCheck_PhotoDeleteFails_ProductStillMarkedDeleted()
    {
        // Storage failures must not block the soft-delete: a stale blob is cheaper than
        // a product stuck in DeletionPending forever.
        Product product = BuildProduct(ProductStatus.DeletionPending);

        product.Photos.Add(new ProductPhoto
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            StorageKey = "product-photos/t/p/1.webp",
            ExternalId = "123_1_thumbnail",
            SizeVariant = "thumbnail",
            DisplayOrder = 1,
            OriginalFileName = "1.webp",
            ContentType = "image/webp",
            Source = "Wildberries",
            Status = ProductPhotoStatus.Uploaded,
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1),
        });

        Mock<IProductRepository> repositoryMock = BuildRepositoryMock(product);

        Mock<IProductPhotoService> photoServiceMock = new Mock<IProductPhotoService>();
        photoServiceMock
            .Setup(s => s.DeletePhotosAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("bucket unreachable"));

        ProductDeletionService service = BuildDeletionService(
            repositoryMock.Object,
            new Mock<IEventPublisher>().Object,
            photoServiceMock.Object);

        // Act — must not throw
        Func<Task> act = () => service.CompleteOrdersCheckAsync(
            new ProductOrdersCheckCompletedEvent
            {
                ProductId = product.Id,
                HasOrders = false,
                OrderCount = 0,
                CheckedAt = DateTimeOffset.UtcNow,
            },
            CancellationToken.None);

        await act.Should().NotThrowAsync();

        // Assert: product is deleted despite the storage error
        product.Status.Should().Be(ProductStatus.Deleted);
        product.DeletedAt.Should().NotBeNull();
        repositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // ------------------------------------------------------------------------- builders

    /// <summary>
    /// Projects the card the test built into the lifecycle row the repository now returns to the
    /// deletion status handler, so the assertions keep comparing against the same product.
    /// </summary>
    private static ProductDeletionState ToDeletionState(Product product)
    {
        return new ProductDeletionState
        {
            ProductId = product.Id,
            Status = product.Status,
            DeletionRequestedAt = product.DeletionRequestedAt,
            DeletedAt = product.DeletedAt,
        };
    }

    private static Product BuildProduct(
        ProductStatus status,
        string? name = null,
        int channelProductCount = 2)
    {
        Product product = new Product
        {
            Id = Guid.NewGuid(),
            Code = "C-" + Guid.NewGuid().ToString("N")[..8],
            Sku = "SKU-" + Guid.NewGuid().ToString("N")[..8],
            Name = name ?? "Test product",
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
        };

        // States are reached through the domain transitions, the same way production does; the
        // status itself is no longer writable from the outside.
        DateTimeOffset now = DateTimeOffset.UtcNow.AddDays(-5);

        switch (status)
        {
            case ProductStatus.Archived:
                product.TryArchive(now);
                break;

            case ProductStatus.DeletionPending:
                product.TryRequestDeletion(now);
                break;

            case ProductStatus.DeletionFailed:
                product.TryRequestDeletion(now);
                product.TryFailDeletion();
                break;

            case ProductStatus.Deleted:
                product.TryCompleteDeletion(now);
                break;
        }

        for (int i = 0; i < channelProductCount; i++)
        {
            Guid channelId = Guid.NewGuid();

            // GetProductQueryHandler/GetProductsQueryHandler map cp.Channel.Name/Code, which in
            // production is always loaded via Include(cp => cp.Channel) -- a manually built
            // ChannelProduct needs the same navigation set, or the mapping throws a NullReferenceException.
            Channel channel = new Channel
            {
                Id = channelId,
                Name = "Test channel",
                Code = "wildberries",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
            };

            product.ChannelProducts.Add(new ChannelProduct
            {
                Id = Guid.NewGuid(),
                ProductId = product.Id,
                ChannelId = channelId,
                Channel = channel,
                ExternalProductId = "EXT-" + Guid.NewGuid().ToString("N")[..8],

                // The card is listed in the channel regardless of the product's catalogue status.
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-10),
            });
        }

        return product;
    }

    private static Mock<IProductRepository> BuildRepositoryMock(Product product)
    {
        Mock<IProductRepository> repositoryMock = new Mock<IProductRepository>();

        repositoryMock
            .Setup(r => r.GetWithChannelProductsByIdAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        repositoryMock
            .Setup(r => r.GetByIdAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        repositoryMock
            .Setup(r => r.GetWithPhotosByIdAsync(product.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(product);

        repositoryMock
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        return repositoryMock;
    }

    private RequestProductDeletionCommandHandler BuildDeletionRequestHandler(
        Mock<IProductRepository> repositoryMock,
        Mock<IEventPublisher> eventPublisherMock)
    {
        return new RequestProductDeletionCommandHandler(
            BuildDeletionService(repositoryMock.Object, eventPublisherMock.Object, BuildPhotoServiceMock().Object));
    }

    private ProductDeletionService BuildDeletionService(
        IProductRepository repository,
        IEventPublisher eventPublisher,
        IProductPhotoService photoService)
    {
        return new ProductDeletionService(
            repository,
            eventPublisher,
            BuildTenantContext().Object,
            photoService,
            Mock.Of<ILogger<ProductDeletionService>>(),
            TimeProvider.System);
    }

    /// <summary>
    /// Photo service stub for tests that are not about photos: deletion is a no-op and a
    /// URL is always produced, so a fixture that gains photos later still exercises the
    /// real mapping instead of failing on a null.
    /// </summary>
    private static Mock<IProductPhotoService> BuildPhotoServiceMock()
    {
        Mock<IProductPhotoService> photoServiceMock = new Mock<IProductPhotoService>();

        photoServiceMock
            .Setup(s => s.DeletePhotosAsync(
                It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        photoServiceMock
            .Setup(s => s.GetPublicUrl(It.IsAny<string>()))
            .Returns((string storageKey) => $"https://storage.example/{storageKey}");

        return photoServiceMock;
    }

    private Mock<ITenantContext> BuildTenantContext()
    {
        Mock<ITenantContext> tenantContextMock = new Mock<ITenantContext>();
        tenantContextMock.Setup(t => t.TenantId).Returns(_tenantId);
        return tenantContextMock;
    }

    private static CatalogDbContext BuildCatalogContext(Mock<ITenantContext> tenantContextMock)
    {
        DbContextOptions<CatalogDbContext> options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseInMemoryDatabase("catalog-product-lifecycle-" + Guid.NewGuid())
            .Options;

        return new CatalogDbContext(options, tenantContextMock.Object);
    }

    private static SalesDbContext BuildSalesContext(Mock<ITenantContext> tenantContextMock)
    {
        DbContextOptions<SalesDbContext> options = new DbContextOptionsBuilder<SalesDbContext>()
            .UseInMemoryDatabase("sales-product-lifecycle-" + Guid.NewGuid())
            .Options;

        return new SalesDbContext(options, tenantContextMock.Object);
    }

    private static Order BuildOrder(Guid channelProductId)
    {
        // The catalogue link and all money now live on the line; the header keeps reported facts only.
        return new Order
        {
            Id = Guid.NewGuid(),
            ExternalOrderId = "ORD-" + Guid.NewGuid().ToString("N")[..8],
            ChannelId = Guid.NewGuid(),
            OrderDate = DateTimeOffset.UtcNow.AddDays(-1),
            Status = OrderStatus.Created,
            ExternalStatus = "created",
            Currency = "RUB",
            FirstImportedAt = DateTimeOffset.UtcNow,
            LastImportedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            Lines = new List<OrderLine>
            {
                new OrderLine
                {
                    Id = Guid.NewGuid(),
                    LineKey = "line-" + Guid.NewGuid().ToString("N")[..8],
                    ExternalProductId = channelProductId.ToString("N"),
                    Quantity = 1,
                    UnitPrice = 1000m,
                    Currency = "RUB",
                    ChannelProductId = channelProductId,
                    CreatedAt = DateTimeOffset.UtcNow,
                },
            },
        };
    }

    private static async Task SeedOrdersAsync(SalesDbContext salesContext, params Order[] orders)
    {
        salesContext.Orders.AddRange(orders);
        await salesContext.SaveChangesAsync();
    }
}
