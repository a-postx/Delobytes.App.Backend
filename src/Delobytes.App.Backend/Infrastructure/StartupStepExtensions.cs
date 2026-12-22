using Delobytes.App.Backend.Contracts.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Infrastructure;

/// <summary>
/// Runs module startup steps once per host start, after migrations and before the host begins
/// serving, in module registration order.
/// </summary>
public static class StartupStepExtensions
{
    /// <summary>
    /// Runs every registered <see cref="IStartupStep"/> in registration order. A failure is not
    /// swallowed — the caller logs it and stops the host.
    /// </summary>
    /// <param name="serviceProvider">Root service provider.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task RunStartupStepsAsync(this IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
    {
        using IServiceScope scope = serviceProvider.CreateScope();
        ILogger<Program> logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

        foreach (IStartupStep step in scope.ServiceProvider.GetServices<IStartupStep>())
        {
            logger.LogInformation("Running startup step: {Step}", step.Name);
            await step.RunAsync(cancellationToken);
            logger.LogInformation("Startup step finished: {Step}", step.Name);
        }
    }
}
