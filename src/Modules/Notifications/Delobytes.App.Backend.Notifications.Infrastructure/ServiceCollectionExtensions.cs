using Delobytes.App.Backend.Contracts.Modules;
using Delobytes.App.Backend.Contracts.Notifications;
using Delobytes.App.Backend.Notifications.Application.Interfaces;
using Delobytes.App.Backend.Notifications.Application.Options;
using Delobytes.App.Backend.Notifications.Application.Processors;
using Delobytes.App.Backend.Notifications.Application.Templates;
using Delobytes.App.Backend.Notifications.Infrastructure.BackgroundServices;
using Delobytes.App.Backend.Notifications.Infrastructure.Messaging;
using Delobytes.App.Backend.Notifications.Infrastructure.Outbox;
using Delobytes.App.Backend.Notifications.Infrastructure.Persistence;
using Delobytes.App.Backend.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Notifications.Infrastructure;

/// <summary>
/// Registers Notifications module infrastructure services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds Notifications infrastructure services to the DI container.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Configuration.</param>
    /// <param name="connectionString">Connection string.</param>
    /// <param name="mailerApiKey">SMTP.BZ API key.</param>
    /// <returns>The same <see cref="IServiceCollection"/> for chaining.</returns>
    public static IServiceCollection AddNotificationsInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string? connectionString,
        string? mailerApiKey)
    {
        if (connectionString == null)
        {
            throw new InvalidOperationException("Connection string is not configured.");
        }

        services.AddOptions<NotificationsOptions>()
            .Bind(configuration.GetSection("Notifications"));

        services.AddModuleDbContext<NotificationsDbContext>((_, options) =>
            options.UseNpgsql(connectionString, npgsqlOptions =>
                npgsqlOptions.MigrationsHistoryTable("__NotificationsMigrationsHistory", "notifications")));

        services.AddScoped<IEmailOutbox, EmailOutbox>();
        services.AddScoped<IEmailMessageRepository, Persistence.Repositories.EmailMessageRepository>();
        services.AddScoped<EmailMessageProcessor>();
        services.AddSingleton<EmailRenderer>();

        bool enabled = configuration.GetValue<bool?>("Notifications:Enabled") ?? true;

        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(mailerApiKey))
            {
                throw new InvalidOperationException("Mailer API key is not configured while Notifications are enabled.");
            }

            services.AddHttpClient("SmtpBz", client =>
            {
                client.BaseAddress = new Uri("https://api.smtp.bz/v1/");
                client.Timeout = TimeSpan.FromSeconds(15);
            });

            services.AddScoped<IEmailSender>(sp =>
            {
                IHttpClientFactory factory = sp.GetRequiredService<IHttpClientFactory>();
                IOptions<NotificationsOptions> options = sp.GetRequiredService<IOptions<NotificationsOptions>>();
                return new SmtpBzEmailSender(factory.CreateClient("SmtpBz"), options, mailerApiKey);
            });
        }
        else
        {
            // No-op sender keeps local runs and HTTP tests free of outbound mail; messages are
            // still recorded in the outbox. Same "deliberate choice for tests and local runs"
            // reasoning used for the in-memory transport.
            services.AddScoped<IEmailSender, NoopEmailSender>();
        }

        services.AddModuleHostedService<EmailDispatchHostedService>(configuration);

        return services;
    }
}
