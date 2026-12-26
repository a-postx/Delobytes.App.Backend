using Delobytes.App.Backend.Identity.Application.Services;
using FluentAssertions;

namespace Delobytes.App.Backend.Tests.Application.Identity.Commands;

/// <summary>
/// Tests for the PKCE S256 and opaque token helpers.
/// </summary>
public class OAuthPkceTests
{
    [Fact]
    public void CreateCodeChallenge_MatchesRfc7636TestVector()
    {
        // RFC 7636 Appendix B.
        const string verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";

        string challenge = OAuthPkce.CreateCodeChallenge(verifier);

        challenge.Should().Be("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM");
    }

    [Fact]
    public void CreateCodeVerifier_ProducesBase64UrlCharactersWithinRfcLength()
    {
        // Act
        string verifier = OAuthPkce.CreateCodeVerifier();

        // Assert
        verifier.Should().HaveLength(43);
        verifier.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
    }

    [Fact]
    public void CreateToken_ProducesUniqueBase64UrlValues()
    {
        // Act
        string first = OAuthPkce.CreateToken();
        string second = OAuthPkce.CreateToken();

        // Assert
        first.Should().HaveLength(43);
        first.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
        second.Should().NotBe(first);
    }

    [Fact]
    public void Hash_IsLowercaseHexSha256AndDeterministic()
    {
        // Act
        string first = OAuthPkce.Hash("raw-token");
        string second = OAuthPkce.Hash("raw-token");
        string other = OAuthPkce.Hash("other-token");

        // Assert
        first.Should().HaveLength(64);
        first.Should().MatchRegex("^[0-9a-f]{64}$");
        first.Should().Be(second);
        first.Should().NotBe(other);
    }

    [Fact]
    public void FixedTimeEquals_ComparesValuesAndRejectsNulls()
    {
        // Assert
        OAuthPkce.FixedTimeEquals("abc", "abc").Should().BeTrue();
        OAuthPkce.FixedTimeEquals("abc", "abd").Should().BeFalse();
        OAuthPkce.FixedTimeEquals(null, "abc").Should().BeFalse();
        OAuthPkce.FixedTimeEquals("abc", null).Should().BeFalse();
        OAuthPkce.FixedTimeEquals(null, null).Should().BeFalse();
    }
}
