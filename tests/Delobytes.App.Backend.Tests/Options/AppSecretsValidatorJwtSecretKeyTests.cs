using Delobytes.App.Backend.Contracts.Secrets;
using Delobytes.App.Backend.Options.Validators;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Tests.Options;

/// <summary>
/// Verifies the HS256 signing-key gate in <see cref="AppSecretsValidator"/>:
/// a key shorter than the minimum byte length must stop startup.
/// </summary>
public class AppSecretsValidatorJwtSecretKeyTests
{
    private static AppSecretsValidator BuildValidator()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Observability:UseRemoteSink"] = "false",
            })
            .Build();

        return new AppSecretsValidator(configuration);
    }

    private static AppSecrets ValidSecrets(string? jwtSecretKey = "tests-only-signing-key-0123456789abcdef")
    {
        return new AppSecrets
        {
            ConnectionString = "Host=localhost;Database=delobytes",
            JwtSecretKey = jwtSecretKey,
            MessageBusConnectionString = "amqp://guest:guest@localhost",
        };
    }

    [Fact]
    public void Validate_MissingJwtSecretKey_Fails()
    {
        ValidateOptionsResult result = BuildValidator().Validate(null, ValidSecrets(jwtSecretKey: null));

        result.Succeeded.Should().BeFalse();
        result.Failures.Should().Contain(f => f.Contains("JwtSecretKey"));
    }

    [Fact]
    public void Validate_ShortJwtSecretKey_Fails()
    {
        string shortKey = new string('a', AppSecretsValidator.MinimumJwtSecretKeyBytes - 1);

        ValidateOptionsResult result = BuildValidator().Validate(null, ValidSecrets(shortKey));

        result.Succeeded.Should().BeFalse();
        result.Failures.Should().Contain(f => f.Contains("JwtSecretKey"));
    }

    [Fact]
    public void Validate_JwtSecretKeyAtMinimumLength_Passes()
    {
        string minimumKey = new string('a', AppSecretsValidator.MinimumJwtSecretKeyBytes);

        ValidateOptionsResult result = BuildValidator().Validate(null, ValidSecrets(minimumKey));

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_MultibyteJwtSecretKey_CountsUtf8BytesNotCharacters()
    {
        // 16 Cyrillic characters are 32 UTF-8 bytes, so the key meets the minimum.
        string multibyteKey = new string('ж', AppSecretsValidator.MinimumJwtSecretKeyBytes / 2);

        ValidateOptionsResult result = BuildValidator().Validate(null, ValidSecrets(multibyteKey));

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_ShortMultibyteJwtSecretKey_Fails()
    {
        // 15 Cyrillic characters are 30 UTF-8 bytes, below the minimum despite the character count.
        string shortMultibyteKey = new string('ж', (AppSecretsValidator.MinimumJwtSecretKeyBytes / 2) - 1);

        ValidateOptionsResult result = BuildValidator().Validate(null, ValidSecrets(shortMultibyteKey));

        result.Succeeded.Should().BeFalse();
        result.Failures.Should().Contain(f => f.Contains("JwtSecretKey"));
    }
}
