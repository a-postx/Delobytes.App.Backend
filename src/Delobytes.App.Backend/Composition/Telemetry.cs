using System.Diagnostics;
using Delobytes.App.Backend.Contracts.Observability;
using Delobytes.App.Backend.Contracts.Secrets;
using Delobytes.App.Backend.Options;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Delobytes.App.Backend.Composition;

internal static class Telemetry
{
    public const string ActivitySourceName = "Delobytes.App.Backend";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    public static WebApplicationBuilder AddTelemetry(this WebApplicationBuilder builder)
    {
        ObservabilityOptions options = builder.Configuration
            .GetSection("Observability")
            .Get<ObservabilityOptions>() ?? new ObservabilityOptions();

        if (options.SamplingRatio < 0d || options.SamplingRatio > 1d)
        {
            throw new InvalidOperationException(
                $"Observability:SamplingRatio must be between 0 and 1, got {options.SamplingRatio}.");
        }

        AppSecrets secrets = builder.Configuration.GetRequiredAppSecrets();

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(
                    serviceName: Program.AppName ?? "delobytes-app-backend",
                    serviceVersion: Program.AppVersion?.ToString() ?? "0.0.0")
                .AddAttributes(new Dictionary<string, object>
                {
                    ["deployment.environment.name"] = builder.Environment.EnvironmentName,
                    ["service.instance.id"] = Node.Id,
                    ["host.name"] = Environment.MachineName,
                }))
            .WithTracing(tracing =>
            {
                tracing
                    .SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(options.SamplingRatio)))
                    .AddAspNetCoreInstrumentation(aspnet =>
                    {
                        aspnet.Filter = context => !context.Request.Path.StartsWithSegments("/metrics");
                        aspnet.RecordException = true;
                    })
                    .AddHttpClientInstrumentation()
                    .AddSource("MassTransit")
                    .AddSource("Npgsql")
                    .AddSource(ActivitySourceName);

                if (options.OtlpEnabled)
                {
                    tracing.AddOtlpExporter(otlp => ConfigureOtlpExporter(otlp, options, secrets));
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(DelobytesMetrics.MeterName)
                    .AddMeter("Npgsql")
                    .AddMeter("MassTransit");

                if (options.OtlpEnabled)
                {
                    metrics.AddOtlpExporter(otlp => ConfigureOtlpExporter(otlp, options, secrets));
                }

                if (options.PrometheusEnabled)
                {
                    metrics.AddPrometheusExporter();
                }
            });

        return builder;
    }

    private static void ConfigureOtlpExporter(
        OtlpExporterOptions exporter,
        ObservabilityOptions options,
        AppSecrets secrets)
    {
        if (string.IsNullOrWhiteSpace(options.OtlpEndpoint)
            || !Uri.TryCreate(options.OtlpEndpoint, UriKind.Absolute, out Uri? endpoint))
        {
            throw new InvalidOperationException(
                "Observability:OtlpEndpoint must be an absolute URI when Observability:OtlpEnabled is true.");
        }

        exporter.Endpoint = endpoint;

        if (!string.IsNullOrWhiteSpace(secrets.OtlpHeaders))
        {
            exporter.Headers = secrets.OtlpHeaders;
        }
    }
}
