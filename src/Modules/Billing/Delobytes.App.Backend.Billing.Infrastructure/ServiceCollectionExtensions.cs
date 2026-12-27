using Delobytes.App.Backend.Billing.Application.Interfaces;
using Delobytes.App.Backend.Billing.Application.Options;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence;
using Delobytes.App.Backend.Billing.Infrastructure.Persistence.Repositories;
using Delobytes.App.Backend.Billing.Infrastructure.Services;
using Delobytes.App.Backend.Contracts.Interfaces;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.Billing.Infrastructure;

/// <summary>
/// Registers Billing module infrastructure services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds Billing infrastructure services to the DI container.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="connectionString">PostgreSQL connection string.</param>
    /// <param name="configuration">Application configuration.</param>
    /// <param name="backOfficeApiKey">Secret key for back-office billing endpoints.</param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddBillingInfrastructure(
        this IServiceCollection services,
        string? connectionString,
        IConfiguration? configuration = null,
        string? backOfficeApiKey = null)
    {
        if (connectionString == null)
        {
            throw new InvalidOperationException("Connection string is not configured.");
        }

        IConfigurationSection billingSection =
            configuration?.GetSection("Billing") ?? new ConfigurationBuilder().Build().GetSection("Billing");
        services.AddOptions<BillingOptions>().Configure(options =>
        {
            billingSection.Bind(options);
            if (!string.IsNullOrWhiteSpace(backOfficeApiKey))
            {
                options.BackOfficeApiKey = backOfficeApiKey;
            }
        });

        services.AddModuleDbContext<BillingDbContext>((_, options) =>
            options.UseNpgsql(connectionString, npgsqlOptions =>
                npgsqlOptions.MigrationsHistoryTable("__BillingMigrationsHistory", "billing")));

        services.AddScoped<IPlanRepository, PlanRepository>();
        services.AddScoped<ITenantPlanStore, TenantPlanStore>();
        services.AddScoped<IInvoiceRepository, InvoiceRepository>();
        services.AddScoped<IBillingAuditRepository, BillingAuditRepository>();
        services.AddScoped<IBillingSequenceStore, BillingSequenceStore>();
        services.AddScoped<IBillingTransactionFactory, BillingTransactionFactory>();
        services.AddScoped<IBillingDocumentRenderer, BillingDocumentRenderer>();
        services.AddScoped<ITenantEntitlementsProvider, TenantEntitlementsProvider>();
        services.AddScoped<ITenantPlanProvisioner, TenantPlanProvisioner>();
        services.AddScoped<PlanCatalogSeeder>();
        services.AddScoped<IDataBackfill, BillingLegacyBackfill>();

        return services;
    }
}
