using Delobytes.App.Backend.Identity.Application.Services;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Identity.LegalEntity;

/// <summary>
/// Tests for InnCheck.
/// </summary>
public class InnCheckTests
{
    [Theory]
    [InlineData("7707083893")]
    [InlineData("7736050003")]
    [InlineData("7712345671")]
    public void IsValid_TenDigitInnWithCorrectChecksum_ReturnsTrue(string inn)
    {
        bool result = InnCheck.IsValid(inn);

        result.Should().BeTrue();
    }

    [Theory]
    [InlineData("771234567859")]
    public void IsValid_TwelveDigitInnWithCorrectChecksum_ReturnsTrue(string inn)
    {
        bool result = InnCheck.IsValid(inn);

        result.Should().BeTrue();
    }

    [Theory]
    [InlineData("7712345678")]
    [InlineData("771234567890")]
    [InlineData("771234567")]
    [InlineData("77123456785")]
    [InlineData("7712345678590")]
    [InlineData("771234567Ч")]
    [InlineData("77 1234567")]
    [InlineData("")]
    [InlineData(null)]
    public void IsValid_InvalidInn_ReturnsFalse(string? inn)
    {
        bool result = InnCheck.IsValid(inn);

        result.Should().BeFalse();
    }
}
