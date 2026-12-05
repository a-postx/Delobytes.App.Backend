using System.Text.Json;
using System.Text.Json.Serialization;
using Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon.Dtos;

namespace Delobytes.App.Backend.Integrations.Infrastructure.ApiClients.Ozon;

/// <summary>
/// Reads both posting-list body shapes. Ozon documents the page wrapped in a <c>result</c> object
/// while the FBO endpoint returns it flat; the presence of <c>result</c> decides the shape, because a
/// missing <c>postings</c> member is indistinguishable from a genuinely empty page.
/// </summary>
internal sealed class OzonPostingListResponseConverter : JsonConverter<OzonPostingListResponse>
{
    public override OzonPostingListResponse? Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);

        JsonElement root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("result", out JsonElement wrapped)
            && wrapped.ValueKind == JsonValueKind.Object)
        {
            root = wrapped;
        }

        return root.Deserialize<OzonPostingListResponse>(OzonJson.PostingListReadOptions);
    }

    public override void Write(
        Utf8JsonWriter writer, OzonPostingListResponse value, JsonSerializerOptions options)
    {
        throw new NotSupportedException("Ozon posting list responses are only read, never written.");
    }
}
