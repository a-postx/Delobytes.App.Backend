using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Delobytes.App.Backend.Integrations.Application.Models;

/// <summary>
/// Reads and merges the JSON blob stored in <see cref="Domain.Entities.Connection.Settings"/>.
/// </summary>
/// <remarks>
/// The blob holds the non-secret half of a channel credential — for Ozon that is the Client ID under
/// <see cref="SellerIdKey"/> — so a key replacement can reuse it instead of asking the user again.
/// </remarks>
public static class ConnectionSettings
{
    /// <summary>Setting that carries the Ozon Client ID.</summary>
    public const string SellerIdKey = "sellerId";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Parses the stored settings. A null, empty or malformed blob yields an empty dictionary: settings
    /// are optional, and a broken one must not take a whole request down.
    /// </summary>
    /// <param name="settings">Raw JSON from the connection.</param>
    /// <param name="logger">Optional logger for a malformed blob.</param>
    /// <returns>Flat string dictionary, never null.</returns>
    public static Dictionary<string, string> Parse(string? settings, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(settings))
        {
            return new Dictionary<string, string>();
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(settings, SerializerOptions)
                ?? new Dictionary<string, string>();
        }
        catch (JsonException ex)
        {
            logger?.LogWarning(ex, "Connection settings are not a flat JSON object; treating them as empty.");

            return new Dictionary<string, string>();
        }
    }

    /// <summary>
    /// Merges the incoming settings over the stored ones.
    /// </summary>
    /// <param name="stored">Raw JSON already saved for the connection.</param>
    /// <param name="incoming">Settings sent by the client, possibly null.</param>
    /// <param name="logger">Optional logger for a malformed stored blob.</param>
    /// <returns>The effective settings, or null when neither side has any.</returns>
    public static Dictionary<string, string>? Merge(
        string? stored,
        Dictionary<string, string>? incoming,
        ILogger? logger = null)
    {
        Dictionary<string, string> merged = Parse(stored, logger);

        if (incoming != null)
        {
            foreach (KeyValuePair<string, string> pair in incoming)
            {
                if (!string.IsNullOrWhiteSpace(pair.Value))
                {
                    merged[pair.Key] = pair.Value;
                }
            }
        }

        return merged.Count == 0 ? null : merged;
    }

    /// <summary>
    /// Returns the Ozon Client ID stored for the connection, if any.
    /// </summary>
    /// <param name="settings">Raw JSON from the connection.</param>
    /// <returns>The stored Client ID, or null.</returns>
    public static string? GetSellerId(string? settings)
    {
        return Parse(settings).TryGetValue(SellerIdKey, out string? sellerId)
            && !string.IsNullOrWhiteSpace(sellerId)
                ? sellerId
                : null;
    }
}
