using Delobytes.App.Backend.Contracts.Secrets;
using Delobytes.App.Backend.Options.Validators;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Tests.Options;

/// <summary>
/// Verifies the OTLP endpoint gate in <see cref="AppSecretsValidator"/>:
/// enabling OTLP without an endpoint must stop startup.
/// </summary>
public class AppSecretsValidatorOtlpTests
{
    private static AppSecretsValidator BuildValidator(Dictionary<string, string?> configValues)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(configValues)
            .Build();

        return new AppSecretsValidator(configuration);
    }

    private static AppSecrets ValidSecrets()
    {
        return new AppSecrets
        {
            ConnectionString = "Host=localhost;Database=delobytes",
            JwtSecretKey = "tests-only-signing-key-0123456789abcdef",
            MessageBusConnectionString = "amqp://guest:guest@localhost",
            MailerApiKey = "mailer-key",
            ElasticSearchUrl = "http://localhost:9200",
            ElasticSearchUser = "elastic",
            ElasticSearchPassword = "elastic",
        };
    }

    [Fact]
    public void Validate_OtlpEnabledWithoutEndpoint_Fails()
    {
        Dictionary<string, string?> config = new Dictionary<string, string?>
        {
            ["Observability:UseRemoteSink"] = "false",
            ["Observability:OtlpEnabled"] = "true",
        };

        ValidateOptionsResult result = BuildValidator(config).Validate(null, ValidSecrets());

        result.Succeeded.Should().BeFalse();
        result.Failures.Should().Contain(f => f.Contains("OtlpEndpoint"));
    }

    [Fact]
    public void Validate_OtlpEnabledWithEndpoint_Passes()
    {
        Dictionary<string, string?> config = new Dictionary<string, string?>
        {
            ["Observability:UseRemoteSink"] = "false",
            ["Observability:OtlpEnabled"] = "true",
            ["Observability:OtlpEndpoint"] = "http://otel-collector:4317",
        };

        ValidateOptionsResult result = BuildValidator(config).Validate(null, ValidSecrets());

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_OtlpDisabledWithoutEndpoint_Passes()
    {
        Dictionary<string, string?> config = new Dictionary<string, string?>
        {
            ["Observability:UseRemoteSink"] = "false",
            ["Observability:OtlpEnabled"] = "false",
        };

        ValidateOptionsResult result = BuildValidator(config).Validate(null, ValidSecrets());

        result.Succeeded.Should().BeTrue();
    }
}
