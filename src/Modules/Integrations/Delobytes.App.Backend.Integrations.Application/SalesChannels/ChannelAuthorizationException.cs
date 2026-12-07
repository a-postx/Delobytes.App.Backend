namespace Delobytes.App.Backend.Integrations.Application.SalesChannels;

/// <summary>
/// A channel rejected the connection's credentials. Carries the classification, so a caller can
/// decide whether the whole connection has to stop or only the current run.
/// </summary>
public sealed class ChannelAuthorizationException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ChannelAuthorizationException"/> class.
    /// </summary>
    /// <param name="failure">Why the credentials were rejected.</param>
    /// <param name="statusCode">HTTP status the channel answered with.</param>
    /// <param name="providerMessage">Verbatim channel message, when one was reported.</param>
    /// <param name="message">Human-readable explanation for the run and the user.</param>
    public ChannelAuthorizationException(
        ChannelAuthorizationFailure failure,
        int statusCode,
        string? providerMessage,
        string message)
        : base(message)
    {
        Failure = failure;
        StatusCode = statusCode;
        ProviderMessage = providerMessage;
    }

    /// <summary>
    /// Gets why the credentials were rejected.
    /// </summary>
    public ChannelAuthorizationFailure Failure { get; }

    /// <summary>
    /// Gets the HTTP status the channel answered with.
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// Gets the verbatim channel message, when one was reported.
    /// </summary>
    public string? ProviderMessage { get; }

    /// <summary>
    /// Gets a value indicating whether every request of the connection will fail, so its jobs must
    /// stop instead of being retried on schedule.
    /// </summary>
    public bool IsTerminal => Failure is ChannelAuthorizationFailure.Expired or ChannelAuthorizationFailure.Invalid;
}
