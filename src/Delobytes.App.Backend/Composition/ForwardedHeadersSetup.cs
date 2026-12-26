using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Delobytes.App.Backend.Composition;

internal static class ForwardedHeadersSetup
{
    private const string SectionName = "ForwardedHeaders";
    private const string DefaultHeaders = "XForwardedFor,XForwardedProto";

    public static WebApplication UseConfiguredForwardedHeaders(this WebApplication app)
    {
        ForwardedHeadersOptions? options = BuildOptions(app.Configuration);
        if (options is not null)
        {
            app.UseForwardedHeaders(options);
        }

        return app;
    }

    internal static ForwardedHeadersOptions? BuildOptions(IConfiguration configuration)
    {
        IConfigurationSection section = configuration.GetSection(SectionName);

        if (!section.GetValue("Enabled", true))
        {
            return null;
        }

        string headersValue = section.GetValue("Headers", DefaultHeaders) ?? DefaultHeaders;
        if (!Enum.TryParse(headersValue, ignoreCase: true, out ForwardedHeaders headers)
            || headers == ForwardedHeaders.None)
        {
            throw new InvalidOperationException(
                $"ForwardedHeaders:Headers value '{headersValue}' is not a valid ForwardedHeaders combination.");
        }

        int forwardLimit = section.GetValue("ForwardLimit", 1);
        if (forwardLimit < 1)
        {
            throw new InvalidOperationException("ForwardedHeaders:ForwardLimit must be at least 1.");
        }

        ForwardedHeadersOptions options = new()
        {
            ForwardedHeaders = headers,
            ForwardLimit = forwardLimit,
        };

        foreach (string proxy in ReadEntries(section, "KnownProxies"))
        {
            if (!IPAddress.TryParse(proxy, out IPAddress? address))
            {
                throw new InvalidOperationException(
                    $"ForwardedHeaders:KnownProxies entry '{proxy}' is not a valid IP address.");
            }

            options.KnownProxies.Add(address);
        }

        foreach (string network in ReadEntries(section, "KnownNetworks"))
        {
            if (!System.Net.IPNetwork.TryParse(network, out System.Net.IPNetwork parsedNetwork))
            {
                throw new InvalidOperationException(
                    $"ForwardedHeaders:KnownNetworks entry '{network}' is not a valid CIDR network.");
            }

            options.KnownIPNetworks.Add(parsedNetwork);
        }

        return options;
    }

    private static string[] ReadEntries(IConfigurationSection section, string key)
    {
        string[]? entries = section.GetSection(key).Get<string[]>();

        return entries is null
            ? Array.Empty<string>()
            : entries.Where(entry => !string.IsNullOrWhiteSpace(entry)).Select(entry => entry.Trim()).ToArray();
    }
}
