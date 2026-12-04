namespace Delobytes.App.Backend.Contracts.Notifications;

/// <summary>
/// A request to enqueue one transactional email.
/// </summary>
public sealed class EmailRequest
{
    /// <summary>
    /// Gets or sets the business purpose that selects the template family.
    /// </summary>
    public EmailPurpose Purpose { get; init; }

    /// <summary>
    /// Gets or sets the recipient email address.
    /// </summary>
    public string ToEmail { get; init; } = default!;

    /// <summary>
    /// Gets or sets the optional recipient display name.
    /// </summary>
    public string? ToName { get; init; }

    /// <summary>
    /// Gets or sets the template data (token, display name, optional frontendBaseUrl override).
    /// </summary>
    public IReadOnlyDictionary<string, string> Data { get; init; } = default!;

    /// <summary>
    /// Gets or sets the stable key used to deduplicate messages. Identity computes it from the
    /// token id so every resend produces a distinct key.
    /// </summary>
    public string DedupeKey { get; init; } = default!;
}
