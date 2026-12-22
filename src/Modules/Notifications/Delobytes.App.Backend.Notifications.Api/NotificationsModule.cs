using System.Reflection;
using Delobytes.App.Backend.Contracts.Modules;
using Delobytes.App.Backend.Notifications.Application.Processors;
using Delobytes.App.Backend.Notifications.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.Notifications.Api;

/// <summary>
/// Registers the Notifications module with the host.
/// </summary>
public sealed class NotificationsModule : ModuleBase
{
    /// <inheritdoc/>
    public override string Name => "Notifications";

    /// <inheritdoc/>
    public override Assembly HandlerAssembly => typeof(EmailMessageProcessor).Assembly;

    /// <inheritdoc/>
    public override void AddApi(IServiceCollection services)
    {
    }

    /// <inheritdoc/>
    public override void AddInfrastructure(IServiceCollection services, ModuleContext context)
    {
        services.AddNotificationsInfrastructure(
            context.Configuration,
            context.Secrets.ConnectionString,
            context.Secrets.MailerApiKey);
    }
}
