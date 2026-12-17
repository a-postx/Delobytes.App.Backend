using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Delobytes.App.Backend.Contracts.Modules;

/// <summary>
/// Registers module background jobs behind the host-wide <c>Background:Enabled</c> switch, so
/// every module honours the same flag the way the host used to for its own services.
/// </summary>
public static class ModuleBackgroundServiceExtensions
{
    /// <summary>
    /// Configuration key that gates all module background jobs.
    /// </summary>
    public const string BackgroundEnabledKey = "Background:Enabled";

    /// <summary>
    /// Adds a hosted service to the container only when background jobs are enabled.
    /// </summary>
    /// <typeparam name="TService">The hosted service type.</typeparam>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Application configuration, or null to treat background jobs as enabled.</param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddModuleHostedService<TService>(
        this IServiceCollection services,
        IConfiguration? configuration)
        where TService : class, IHostedService
    {
        if (configuration?.GetValue(BackgroundEnabledKey, true) ?? true)
        {
            services.AddHostedService<TService>();
        }

        return services;
    }
}
