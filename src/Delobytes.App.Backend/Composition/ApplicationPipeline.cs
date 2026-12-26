using System.Reflection;
using System.Text.Json;
using Delobytes.App.Backend.Messaging.Events;
using Delobytes.App.Backend.Middleware;
using Delobytes.AspNetCore.Common.Constants;
using Delobytes.AspNetCore.Logging;
using MassTransit;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;

namespace Delobytes.App.Backend.Composition;

internal static class ApplicationPipeline
{
    public static WebApplication UseApiPipeline(this WebApplication app)
    {
        // Rewrite RemoteIpAddress and Request.Scheme from the trusted proxy headers before any
        // middleware (logging, rate limiting, exception handling) reads the client address.
        app.UseConfiguredForwardedHeaders();

        app.UseMiddleware<CorrelationIdMiddleware>();

        app.UseHttpContextLogging();

        app.UseMiddleware<ExceptionHandlingMiddleware>();

        app.UseCors(CorsPolicyNames.AllowAny);

        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "Delobytes App Backend v1");
            options.RoutePrefix = "swagger";
        });

        app.UseRateLimiter();

        // Authentication & authorization middleware must come before MapControllers.
        app.UseAuthentication()
            .UseClaimsLogging();
        app.UseAuthorization();

        return app;
    }

    public static WebApplication MapSystemEndpoints(this WebApplication app)
    {
        app.MapGet("/status", () =>
        {
            return Results.Ok(new
            {
                status = "ok",
                version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0",
                timestamp = DateTimeOffset.UtcNow,
            });
        })
            .WithName("Status")
            .WithTags("System")
            .Produces<object>(StatusCodes.Status200OK);

        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
        });

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = WriteHealthReport,
        });

        bool prometheusEnabled = app.Configuration.GetValue("Observability:PrometheusEnabled", true);
        if (prometheusEnabled)
        {
            app.MapPrometheusScrapingEndpoint("/metrics");
        }

        app.MapControllers();

        return app;
    }

    private static async Task WriteHealthReport(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        JsonSerializerOptions jsonOptions = new(JsonSerializerDefaults.Web);
        string result = JsonSerializer.Serialize(
            new
            {
                status = report.Status.ToString(),
                totalDuration = report.TotalDuration,
                entries = report.Entries.ToDictionary(
                    e => e.Key,
                    e => new
                    {
                        status = e.Value.Status.ToString(),
                        duration = e.Value.Duration,
                        description = e.Value.Description,
                    }),
            },
            jsonOptions);
        await context.Response.WriteAsync(result);
    }

    /// <summary>
    /// Publishes a startup event so that a misconfigured broker becomes visible in logs immediately.
    /// </summary>
    public static async Task PublishStartedEventAsync(this WebApplication app)
    {
        string appVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0";

        using IServiceScope publishScope = app.Services.CreateScope();
        IPublishEndpoint publishEndpoint = publishScope.ServiceProvider.GetRequiredService<IPublishEndpoint>();

        await publishEndpoint.Publish(new AppStartedEvent
        {
            StartedAt = DateTimeOffset.UtcNow,
            ApplicationVersion = appVersion,
        });
    }
}
