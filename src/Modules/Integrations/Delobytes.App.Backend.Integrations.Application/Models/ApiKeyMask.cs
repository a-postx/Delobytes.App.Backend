namespace Delobytes.App.Backend.Integrations.Application.Models;

/// <summary>
/// Presents an API key without leaking it.
/// </summary>
/// <remarks>
/// The mask has a fixed width: a proportional one (one asterisk per hidden character) both disclosed
/// the key length and produced a string long enough to overflow the card it was rendered in.
/// </remarks>
public static class ApiKeyMask
{
    private const string Prefix = "******";
    private const int VisibleSuffixLength = 6;

    public static string? Mask(string? apiKey)
    {
        if (string.IsNullOrEmpty(apiKey))
        {
            return null;
        }

        string suffix = apiKey.Length > VisibleSuffixLength
            ? apiKey[^VisibleSuffixLength..]
            : string.Empty;

        return Prefix + suffix;
    }
}
