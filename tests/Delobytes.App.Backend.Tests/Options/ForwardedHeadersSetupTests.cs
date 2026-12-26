using System.Net;
using Delobytes.App.Backend.Composition;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

namespace Delobytes.App.Backend.Tests.Options;

/// <summary>
/// Tests for parsing the ForwardedHeaders configuration section.
/// </summary>
public sealed class ForwardedHeadersSetupTests
{
    [Fact]
    public void BuildOptions_ReadsHeadersProxiesAndNetworks()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:Enabled"] = "true",
                ["ForwardedHeaders:Headers"] = "XForwardedFor, XForwardedProto",
                ["ForwardedHeaders:ForwardLimit"] = "2",
                ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.5",
                ["ForwardedHeaders:KnownNetworks:0"] = "10.0.0.0/8",
            })
            .Build();

        ForwardedHeadersOptions? options = ForwardedHeadersSetup.BuildOptions(configuration);

        options.Should().NotBeNull();
        options!.ForwardedHeaders.Should().Be(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
        options.ForwardLimit.Should().Be(2);
        options.KnownProxies.Should().Contain(IPAddress.Parse("10.0.0.5"));
        options.KnownIPNetworks.Should().Contain(System.Net.IPNetwork.Parse("10.0.0.0/8"));
    }

    [Fact]
    public void BuildOptions_Disabled_ReturnsNull()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:Enabled"] = "false",
            })
            .Build();

        ForwardedHeadersSetup.BuildOptions(configuration).Should().BeNull();
    }

    [Fact]
    public void BuildOptions_InvalidNetwork_Throws()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownNetworks:0"] = "not-a-cidr",
            })
            .Build();

        Action act = () => ForwardedHeadersSetup.BuildOptions(configuration);

        act.Should().Throw<InvalidOperationException>();
    }
}
