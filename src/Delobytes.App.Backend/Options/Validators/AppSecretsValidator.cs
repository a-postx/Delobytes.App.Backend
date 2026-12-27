using System.Text;
using Delobytes.App.Backend.Contracts.Secrets;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Options.Validators;

/// <summary>
/// Валидатор секретов приложения.
/// </summary>
public class AppSecretsValidator : IValidateOptions<AppSecrets>
{
    /// <summary>
    /// Minimum length in UTF-8 bytes of the HS256 signing key; a shorter key weakens token security.
    /// </summary>
    public const int MinimumJwtSecretKeyBytes = 32;

    private readonly IConfiguration _configuration;

    public AppSecretsValidator(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, AppSecrets options)
    {
        List<string> failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            failures.Add($"{nameof(options.ConnectionString)} secret is not found.");
        }

        if (string.IsNullOrWhiteSpace(options.JwtSecretKey))
        {
            failures.Add($"{nameof(options.JwtSecretKey)} secret is not found.");
        }
        else if (Encoding.UTF8.GetByteCount(options.JwtSecretKey) < MinimumJwtSecretKeyBytes)
        {
            failures.Add($"{nameof(options.JwtSecretKey)} secret must be at least {MinimumJwtSecretKeyBytes} bytes.");
        }

        // The in-memory transport is a deliberate choice for tests and local runs. Anywhere else a
        // missing broker must stop startup: events would be accepted and silently dropped.
        bool useInMemoryTransport = _configuration.GetValue<bool>("Messaging:UseInMemory");
        if (!useInMemoryTransport && string.IsNullOrWhiteSpace(options.MessageBusConnectionString))
        {
            failures.Add($"{nameof(options.MessageBusConnectionString)} secret is not found.");
        }

        // Email is enabled only where Notifications:Enabled is explicitly true (staging and
        // production). With it off, the sender is a no-op, so a missing key must not stop startup.
        bool notificationsEnabled = _configuration.GetValue<bool>("Notifications:Enabled");
        if (notificationsEnabled && string.IsNullOrWhiteSpace(options.MailerApiKey))
        {
            failures.Add($"{nameof(options.MailerApiKey)} secret is not found.");
        }

        // Shipping logs to OpenSearch is on by default; if it is on, the secrets must be there,
        // otherwise the sink is skipped and centralised logging is silently lost.
        bool useRemoteSink = _configuration.GetValue<bool?>("Observability:UseRemoteSink") ?? true;
        if (useRemoteSink)
        {
            if (string.IsNullOrWhiteSpace(options.ElasticSearchUrl))
            {
                failures.Add($"{nameof(options.ElasticSearchUrl)} secret is not found.");
            }

            if (string.IsNullOrWhiteSpace(options.ElasticSearchUser))
            {
                failures.Add($"{nameof(options.ElasticSearchUser)} secret is not found.");
            }

            if (string.IsNullOrWhiteSpace(options.ElasticSearchPassword))
            {
                failures.Add($"{nameof(options.ElasticSearchPassword)} secret is not found.");
            }
        }

        // OTLP export is explicitly enabled per environment; when it is on the endpoint must exist
        // so traces and metrics are not silently dropped.
        bool otlpEnabled = _configuration.GetValue<bool>("Observability:OtlpEnabled");
        if (otlpEnabled && string.IsNullOrWhiteSpace(_configuration["Observability:OtlpEndpoint"]))
        {
            failures.Add("Observability:OtlpEndpoint is not configured.");
        }

        if (failures.Count > 0)
        {
            return ValidateOptionsResult.Fail(failures);
        }
        else
        {
            return ValidateOptionsResult.Success;
        }
    }
}
