using Delobytes.App.Backend.Contracts.Secrets;
using Delobytes.App.Backend.Extensions;
using Delobytes.App.Backend.Infrastructure;

namespace Delobytes.App.Backend.Composition;

internal static class InfrastructureComposition
{
    public static WebApplicationBuilder AddAppInfrastructure(this WebApplicationBuilder builder)
    {
        AppSecrets secrets = builder.Configuration.GetRequiredAppSecrets();

        builder.Services.AddInfrastructure(builder.Configuration, secrets);

        // Null connection string selects the in-memory transport, which is what tests and local
        // development use. Production is guarded by AppSecretsValidator: it refuses to start
        // without a broker unless Messaging:UseInMemory is set explicitly.
        bool useInMemoryTransport = builder.Configuration.GetValue("Messaging:UseInMemory", false)
            || string.IsNullOrWhiteSpace(secrets.MessageBusConnectionString);

        builder.Services.AddMessaging(useInMemoryTransport ? null : secrets.MessageBusConnectionString);

        // Background jobs are registered by each module's infrastructure extension, next to the
        // logic they drive; ModuleBackgroundServiceExtensions gates them by Background:Enabled.
        return builder;
    }
}
