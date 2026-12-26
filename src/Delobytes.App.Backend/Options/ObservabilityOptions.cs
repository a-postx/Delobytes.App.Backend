namespace Delobytes.App.Backend.Options;

/// <summary>
/// OpenTelemetry export settings.
/// </summary>
public class ObservabilityOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether traces and metrics are exported over OTLP.
    /// </summary>
    public bool OtlpEnabled { get; set; }

    /// <summary>
    /// Gets or sets the absolute OTLP endpoint URI.
    /// </summary>
    public string OtlpEndpoint { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the trace sampling ratio between 0 and 1.
    /// </summary>
    public double SamplingRatio { get; set; } = 0.1;

    /// <summary>
    /// Gets or sets a value indicating whether the Prometheus scraping endpoint is mapped.
    /// </summary>
    public bool PrometheusEnabled { get; set; } = true;
}
