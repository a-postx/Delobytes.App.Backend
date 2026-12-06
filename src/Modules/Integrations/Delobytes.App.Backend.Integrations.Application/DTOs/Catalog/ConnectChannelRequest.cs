namespace Delobytes.App.Backend.Integrations.Application.DTOs.Catalog;

/// <summary>
/// Credentials for a catalogue card. The channel is identified by the template code in the route, so
/// the caller does not have to create a channel first.
/// </summary>
public class ConnectChannelRequest
{
    public string ApiKey { get; set; } = default!;

    public string? ApiSecret { get; set; }

    public Dictionary<string, string>? Settings { get; set; }
}
