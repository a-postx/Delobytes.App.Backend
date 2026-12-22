using System.Reflection;
using Delobytes.App.Backend.Catalog.Application.Commands.Products;
using Delobytes.App.Backend.Catalog.Infrastructure;
using Delobytes.App.Backend.Contracts.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.Catalog.Api;

/// <summary>
/// Registers the Catalog module with the host.
/// </summary>
public sealed class CatalogModule : ModuleBase
{
    /// <inheritdoc/>
    public override string Name => "Catalog";

    /// <inheritdoc/>
    public override Assembly HandlerAssembly => typeof(UpdateProductCommand).Assembly;

    /// <inheritdoc/>
    public override void AddApi(IServiceCollection services) => services.AddCatalogApi();

    /// <inheritdoc/>
    public override void AddInfrastructure(IServiceCollection services, ModuleContext context) =>
        services.AddCatalogInfrastructure(context.Secrets.ConnectionString, context.Configuration);
}
