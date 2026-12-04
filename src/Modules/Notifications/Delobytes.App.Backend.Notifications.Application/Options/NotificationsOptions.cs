namespace Delobytes.App.Backend.Notifications.Application.Options;

/// <summary>
/// Options controlling the email dispatcher and sender.
/// </summary>
public sealed class NotificationsOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether real mail is sent. When off, the outbox still records
    /// rows and the sender is a no-op.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the sender identity.
    /// </summary>
    public SenderOptions Sender { get; set; } = new();

    /// <summary>
    /// Gets or sets the link configuration.
    /// </summary>
    public LinksOptions Links { get; set; } = new();

    /// <summary>
    /// Gets or sets the dispatcher configuration.
    /// </summary>
    public DispatchOptions Dispatch { get; set; } = new();
}

/// <summary>
/// Dispatcher batching, cadence and retry limits.
/// </summary>
public sealed class DispatchOptions
{
    /// <summary>
    /// Gets or sets the number of rows claimed per pass.
    /// </summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>
    /// Gets or sets how often the dispatcher runs a pass.
    /// </summary>
    public int IntervalSeconds { get; set; } = 60;

    /// <summary>
    /// Gets or sets the number of send attempts before a message is parked as failed.
    /// </summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>
    /// Gets or sets how old a stuck <see cref="Delobytes.App.Backend.Notifications.Domain.EmailMessageStatus.Sending"/>
    /// row must be before it is reclaimed.
    /// </summary>
    public int StuckSendingMinutes { get; set; } = 5;
}

/// <summary>
/// Sender identity used in the provider envelope.
/// </summary>
public sealed class SenderOptions
{
    /// <summary>
    /// Gets or sets the From email address.
    /// </summary>
    public string FromEmail { get; set; } = "no-reply@delobytes.ru";

    /// <summary>
    /// Gets or sets the From display name.
    /// </summary>
    public string FromName { get; set; } = "Delobytes";
}

/// <summary>
/// Frontend link configuration.
/// </summary>
public sealed class LinksOptions
{
    /// <summary>
    /// Gets or sets the frontend base URL with no trailing slash.
    /// </summary>
    public string FrontendBaseUrl { get; set; } = "https://app.delobytes.ru";
}
