using System.Reflection;
using Delobytes.App.Backend.Contracts.Modules;
using Delobytes.App.Backend.Notifications.Application.Processors;
using Delobytes.App.Backend.Notifications.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Delobytes.App.Backend.Notifications.Api;

/// <summary>
/// Registers the Notifications module with the host.
/// </summary>
public sealed class NotificationsModule : IModule
{
    /// <inheritdoc/>
    public string Name => "Notifications";

    /// <inheritdoc/>
    public Assembly HandlerAssembly => typeof(EmailMessageProcessor).Assembly;

    /// <inheritdoc/>
    public void AddApi(IServiceCollection services)
    {
    }

    /// <inheritdoc/>
    public void AddInfrastructure(IServiceCollection services, ModuleContext context)
    {
        services.AddNotificationsInfrastructure(
            context.Configuration,
            context.Secrets.ConnectionString,
            context.Secrets.MailerApiKey);
    }
}
