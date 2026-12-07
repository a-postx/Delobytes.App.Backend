using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients.Ozon;

/// <summary>
/// Covers the Ozon error envelope parse that feeds the authorization classification.
/// </summary>
public class OzonApiErrorTests
{
    [Fact]
    public void TryParse_ErrorEnvelope_ReadsCodeAndMessage()
    {
        OzonApiError? error = OzonApiError.TryParse("""{"code":7, "message":"Api-key has expired, generate a new one"}""");

        error.Should().NotBeNull();
        error!.Code.Should().Be(7);
        error.Message.Should().Be("Api-key has expired, generate a new one");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void TryParse_NoErrorEnvelope_ReturnsNull(string? body)
    {
        OzonApiError.TryParse(body).Should().BeNull();
    }
}
