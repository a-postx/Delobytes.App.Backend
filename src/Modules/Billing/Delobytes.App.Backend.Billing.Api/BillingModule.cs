using System.Reflection;
using Delobytes.App.Backend.Billing.Application.Queries;
using Delobytes.App.Backend.Billing.Infrastructure;
using Delobytes.App.Backend.Contracts.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.Billing.Api;

/// <summary>
/// Registers the Billing module with the host.
/// </summary>
public sealed class BillingModule : ModuleBase
{
    /// <inheritdoc/>
    public override string Name => "Billing";

    /// <inheritdoc/>
    public override Assembly HandlerAssembly => typeof(GetTenantPlanQuery).Assembly;

    /// <inheritdoc/>
    public override void AddApi(IServiceCollection services) => services.AddBillingApi();

    /// <inheritdoc/>
    public override void AddInfrastructure(IServiceCollection services, ModuleContext context) =>
        services.AddBillingInfrastructure(
            context.Secrets.ConnectionString,
            context.Configuration,
            context.Secrets.BackOfficeApiKey);
}
