namespace Delobytes.App.Backend.Notifications.Application.Templates;

/// <summary>
/// A rendered email: subject, HTML body and plain-text body.
/// </summary>
public sealed class RenderedEmailMessage
{
    /// <summary>
    /// Gets or sets the subject line.
    /// </summary>
    public string Subject { get; set; } = default!;

    /// <summary>
    /// Gets or sets the HTML body (single-column table layout, inline styles).
    /// </summary>
    public string Html { get; set; } = default!;

    /// <summary>
    /// Gets or sets the plain-text body carrying the same link.
    /// </summary>
    public string Text { get; set; } = default!;

    /// <summary>
    /// Gets or sets the provider tag used to group messages in the SMTP.BZ log (the template key).
    /// </summary>
    public string Tag { get; set; } = default!;

    /// <summary>
    /// Gets or sets the recipient email address.
    /// </summary>
    public string ToEmail { get; set; } = default!;
}
