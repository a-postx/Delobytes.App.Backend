namespace Delobytes.App.Backend.Notifications.Application.Templates;

/// <summary>
/// Data a template needs to render one message.
/// </summary>
public sealed class EmailTemplateModel
{
    /// <summary>
    /// Gets or sets the recipient display name (may fall back to the email).
    /// </summary>
    public string DisplayName { get; set; } = default!;

    /// <summary>
    /// Gets or sets the confirmation or reset token.
    /// </summary>
    public string Token { get; set; } = default!;

    /// <summary>
    /// Gets or sets the frontend base URL with no trailing slash.
    /// </summary>
    public string FrontendBaseUrl { get; set; } = default!;

    /// <summary>
    /// Gets or sets the subject of an operational tenant alert.
    /// </summary>
    public string? AlertSubject { get; set; }

    /// <summary>
    /// Gets or sets the plain-text body of an operational tenant alert.
    /// </summary>
    public string? AlertBody { get; set; }
}
