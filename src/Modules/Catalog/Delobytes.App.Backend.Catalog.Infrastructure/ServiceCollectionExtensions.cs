using System.Reflection;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;
using Delobytes.App.Backend.Catalog.Application.Interfaces.Stores;
using Delobytes.App.Backend.Catalog.Application.Numbering;
using Delobytes.App.Backend.Catalog.Application.Products;
using Delobytes.App.Backend.Catalog.Application.Services;
using Delobytes.App.Backend.Catalog.Application.Services.CostCalculation;
using Delobytes.App.Backend.Catalog.Contracts.Lookup;
using Delobytes.App.Backend.Catalog.Domain.Entities;
using Delobytes.App.Backend.Catalog.Infrastructure.BackgroundServices;
using Delobytes.App.Backend.Catalog.Infrastructure.Imaging;
using Delobytes.App.Backend.Catalog.Infrastructure.Lookup;
using Delobytes.App.Backend.Catalog.Infrastructure.Messaging;
using Delobytes.App.Backend.Catalog.Infrastructure.Messaging.Consumers;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Catalog.Infrastructure.Persistence.Stores;
using Delobytes.App.Backend.Catalog.Infrastructure.Services;
using Delobytes.App.Backend.Contracts.Modules;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Persistence;
using FluentValidation;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Delobytes.App.Backend.Catalog.Infrastructure;

/// <summary>
/// Registers Catalog module infrastructure services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds Catalog infrastructure services to the DI container.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="connectionString">Connection string.</param>
    /// <param name="configuration">Application configuration, or null to treat background jobs as enabled.</param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddCatalogInfrastructure(
        this IServiceCollection services,
        string? connectionString,
        IConfiguration? configuration = null)
    {
        if (connectionString == null)
        {
            throw new InvalidOperationException("Connection string is not configured.");
        }

        services.AddModuleDbContext<CatalogDbContext>((_, options) =>
            options.UseNpgsql(connectionString, npgsqlOptions =>
                npgsqlOptions.MigrationsHistoryTable("__CatalogMigrationsHistory", "catalog")));

        services.AddScoped<IChannelRepository, ChannelRepository>();
        services.AddScoped<ISupplierRepository, SupplierRepository>();
        services.AddScoped<IComponentRepository, ComponentRepository>();
        services.AddScoped<IComponentPriceRepository, ComponentPriceRepository>();
        services.AddScoped<IWorkRateRepository, WorkRateRepository>();
        services.AddScoped<IWorkRateVersionRepository, WorkRateVersionRepository>();
        services.AddScoped<IProductWorkRateRepository, ProductWorkRateRepository>();
        services.AddScoped<IBomLineRepository, BomLineRepository>();
        services.AddScoped<IProductDirectCostRepository, ProductDirectCostRepository>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<IProductReadStore, ProductReadStore>();
        services.AddScoped<IChannelProductRepository, ChannelProductRepository>();

        // The read contract other modules resolve SKUs through. Scoped: it reads the scoped
        // CatalogDbContext, whose tenant filter is what keeps the result inside one tenant.
        services.AddScoped<IProductSkuLookup, ProductSkuLookup>();
        services.AddScoped<ITenantUsageProvider, TenantSkusUsageProvider>();

        // Scoped: the transaction belongs to the DbContext of this scope.
        services.AddScoped<ICatalogTransactionFactory, CatalogTransactionFactory>();

        // Numbering: the allocator mutates tracked counter entities, so it lives in the same scope
        // as the DbContext. The validator is registered here as well because the provider and the
        // allocator depend on it, not only the MediatR commands the Api project validates.
        services.TryAddScoped<IValidator<NumberingScheme>, NumberingSchemeValidator>();
        services.AddScoped<INumberingSchemeProvider, NumberingSchemeProvider>();
        services.AddScoped<INumberingSequenceStore, NumberingSequenceStore>();
        services.AddScoped<INumberAllocator, NumberAllocator>();

        // Scoped because the repositories it reads through are bound to the scoped DbContext.
        services.AddScoped<ICostCalculator, ProductCostCalculator>();


        // Marketplace photo downloads are plain unauthenticated GETs, so no message handler
        // and no retry pipeline: a failed photo is reported as Failed and retried by the next
        // import run, which knows the idempotency key and can therefore retry safely.
        services.AddHttpClient(ProductPhotoService.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddScoped<IProductPhotoService, ProductPhotoService>();
        services.AddSingleton(new ProductImageProcessingOptions());
        services.AddSingleton<IImageProcessor, SkiaProductImageProcessor>();
        services.AddScoped<IManualProductPhotoService, ManualProductPhotoService>();

        services.AddScoped<IEventPublisher, MassTransitEventPublisher>();

        services.AddScoped<IProductImportStore, ProductImportStore>();

        // Scoped as well: every part of the batch import works through the same store and change
        // tracker, so one card is processed by one graph of collaborators.
        services.AddScoped<ProductCardMatcher>();
        services.AddScoped<ChannelProductUpserter>();
        services.AddScoped<ProductCodeResolver>();
        services.AddScoped<ProductImportPostProcessingPublisher>();
        services.AddScoped<ProductBatchImporter>();
        services.AddScoped<ChannelProductStateImporter>();
        services.AddScoped<ProductDeletionService>();
        services.AddScoped<ProductOrdersCheckCompletedConsumer>();
        services.AddScoped<ChannelProductReconciliationService>();

        services.AddModuleHostedService<ProductPhotoGarbageCollector>(configuration);

        return services;
    }

    /// <summary>
    /// Registers Catalog module MassTransit consumers.
    /// </summary>
    /// <param name="configurator">MassTransit bus registration configurator.</param>
    public static void AddCatalogConsumers(this IBusRegistrationConfigurator configurator)
    {
        configurator.AddConsumers(Assembly.GetExecutingAssembly());
    }
}
