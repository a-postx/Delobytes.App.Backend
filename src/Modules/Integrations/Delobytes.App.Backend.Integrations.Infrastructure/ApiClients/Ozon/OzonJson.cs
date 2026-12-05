using System.Text.Json;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;

/// <summary>
/// Serializer settings every Ozon body is written and read with. One instance, so a request body and
/// the response read back from it never disagree on naming or number handling.
/// </summary>
internal static class OzonJson
{
    /// <summary>
    /// Settings for every Ozon body, including the posting-list envelope
    /// <see cref="OzonPostingListResponseConverter"/> unwraps.
    /// </summary>
    public static readonly JsonSerializerOptions Options = CreateOptions(withPostingListEnvelope: true);

    /// <summary>
    /// The same settings without the envelope converter, for reading a posting-list body once its
    /// <c>result</c> wrapper has been removed.
    /// </summary>
    public static readonly JsonSerializerOptions PostingListReadOptions = CreateOptions(withPostingListEnvelope: false);

    private static JsonSerializerOptions CreateOptions(bool withPostingListEnvelope)
    {
        JsonSerializerOptions options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        if (withPostingListEnvelope)
        {
            options.Converters.Add(new OzonPostingListResponseConverter());
        }

        return options;
    }
}
