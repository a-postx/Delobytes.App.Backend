using Delobytes.App.Backend.Identity.Infrastructure.Services;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Tests.Infrastructure.Identity;

public class UserTokenHasherTests
{
    private readonly UserTokenHasher _hasher = new();

    [Fact]
    public void Hash_IsStableLowercaseHexOf64Chars()
    {
        // Act
        string first = _hasher.Hash("token-value");
        string second = _hasher.Hash("token-value");

        // Assert
        first.Should().Be(second);
        first.Should().MatchRegex("^[0-9a-f]{64}$");
    }

    [Fact]
    public void Hash_DiffersForDifferentTokens()
    {
        // Act
        string first = _hasher.Hash("token-a");
        string second = _hasher.Hash("token-b");

        // Assert
        first.Should().NotBe(second);
    }

    [Fact]
    public void Generate_ProducesUrlSafeTokenOfExpectedLength()
    {
        // Act
        string first = _hasher.Generate();
        string second = _hasher.Generate();

        // Assert: 32 random bytes encode to 43 base64url characters with no padding.
        first.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
        second.Should().NotBe(first);
    }
}
