using Delobytes.App.Backend.Integrations.Application.SalesChannels;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;
using FluentAssertions;
using Xunit;

namespace Delobytes.App.Backend.Integrations.Tests.ApiClients.Ozon;

/// <summary>
/// Covers the classification that decides whether a rejected Ozon request stops the whole connection:
/// the HTTP status alone is ambiguous, so the domain code in the body is what separates an expired key
/// from a missing role.
/// </summary>
public class OzonAuthorizationTests
{
    [Fact]
    public void Classify_ExpiredKeyCode_ReturnsExpired()
    {
        ChannelAuthorizationFailure? failure = OzonRejectionClassifier.Classify(
            403,
            7,
            "Api-key has expired, generate a new one");

        failure.Should().Be(ChannelAuthorizationFailure.Expired);
    }

    [Fact]
    public void Classify_ExpiredMessageWithoutCode_ReturnsExpired()
    {
        ChannelAuthorizationFailure? failure = OzonRejectionClassifier.Classify(
            403,
            null,
            "Api-key has expired");

        failure.Should().Be(ChannelAuthorizationFailure.Expired);
    }

    [Fact]
    public void Classify_DeactivatedMessage_ReturnsInvalid()
    {
        ChannelAuthorizationFailure? failure = OzonRejectionClassifier.Classify(
            403,
            null,
            "Api-Key is deactivated, use another one or generate a new one");

        failure.Should().Be(ChannelAuthorizationFailure.Invalid);
    }

    [Fact]
    public void Classify_InvalidClientIdCode_ReturnsInvalid()
    {
        ChannelAuthorizationFailure? failure = OzonRejectionClassifier.Classify(
            403,
            16,
            "Client-Id or Api-Key is invalid");

        failure.Should().Be(ChannelAuthorizationFailure.Invalid);
    }

    [Fact]
    public void Classify_MissingRole_ReturnsRoleMissing()
    {
        ChannelAuthorizationFailure? failure = OzonRejectionClassifier.Classify(
            403,
            null,
            "Api-Key is missing a required role for a method");

        failure.Should().Be(ChannelAuthorizationFailure.RoleMissing);
    }

    [Fact]
    public void Classify_IpRestriction_ReturnsIpRestricted()
    {
        ChannelAuthorizationFailure? failure = OzonRejectionClassifier.Classify(
            403,
            null,
            "Api-Key is restricted to specific IP addresses");

        failure.Should().Be(ChannelAuthorizationFailure.IpRestricted);
    }

    [Theory]
    [InlineData(500, 0, "Internal error")]
    [InlineData(429, 0, "Too many requests")]
    [InlineData(400, 0, "Invalid filter")]
    [InlineData(403, 0, "Forbidden")]
    public void Classify_UnrelatedResponse_ReturnsNull(int statusCode, int code, string message)
    {
        ChannelAuthorizationFailure? failure = OzonRejectionClassifier.Classify(
            statusCode,
            code == 0 ? null : code,
            message);

        failure.Should().BeNull();
    }

    [Fact]
    public void BuildMessage_IncludesProviderMessage()
    {
        string message = OzonRejectionClassifier.BuildMessage(
            ChannelAuthorizationFailure.Expired,
            "Api-key has expired, generate a new one");

        message.Should().Contain("истёк");
        message.Should().Contain("Api-key has expired");
    }

    [Fact]
    public void IsTerminal_ExpiredAndInvalid_StopsTheConnection()
    {
        ChannelAuthorizationException expired = new(
            ChannelAuthorizationFailure.Expired, 403, "expired", "message");
        ChannelAuthorizationException roleMissing = new(
            ChannelAuthorizationFailure.RoleMissing, 403, "role", "message");

        expired.IsTerminal.Should().BeTrue();
        roleMissing.IsTerminal.Should().BeFalse();
    }
}
