using System.Collections.Generic;
using Delobytes.App.Backend.Contracts.Secrets;
using Delobytes.App.Backend.Options.Validators;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit;

namespace Delobytes.App.Backend.Tests.Options;

/// <summary>
/// Verifies the Notifications/email secret gate in <see cref="AppSecretsValidator"/>:
/// a missing <c>MailerApiKey</c> only stops startup when <c>Notifications:Enabled</c> is true.
/// </summary>
public class AppSecretsValidatorMailerKeyTests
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
            JwtSecretKey = "jwt-secret",
            MessageBusConnectionString = "amqp://guest:guest@localhost",
            MailerApiKey = "mailer-key",
            ElasticSearchUrl = "http://localhost:9200",
            ElasticSearchUser = "elastic",
            ElasticSearchPassword = "elastic",
        };
    }

    [Fact]
    public void Validate_EnabledWithMissingMailerApiKey_Fails()
    {
        AppSecrets secrets = ValidSecrets();
        secrets.MailerApiKey = null;

        Dictionary<string, string?> config = new Dictionary<string, string?>
        {
            ["Notifications:Enabled"] = "true",
        };

        ValidateOptionsResult result = BuildValidator(config).Validate(null, secrets);

        result.Succeeded.Should().BeFalse();
        result.Failures.Should().Contain(f => f.Contains("MailerApiKey"));
    }

    [Fact]
    public void Validate_DisabledWithMissingMailerApiKey_PassesOnTheEmailGate()
    {
        AppSecrets secrets = ValidSecrets();
        secrets.MailerApiKey = null;

        Dictionary<string, string?> config = new Dictionary<string, string?>
        {
            ["Notifications:Enabled"] = "false",
        };

        ValidateOptionsResult result = BuildValidator(config).Validate(null, secrets);

        // The only thing that could fail here is the email gate; the rest of the secrets are present.
        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_EnabledWithMailerApiKeyPresent_Passes()
    {
        AppSecrets secrets = ValidSecrets();

        Dictionary<string, string?> config = new Dictionary<string, string?>
        {
            ["Notifications:Enabled"] = "true",
        };

        ValidateOptionsResult result = BuildValidator(config).Validate(null, secrets);

        result.Succeeded.Should().BeTrue();
    }
}
