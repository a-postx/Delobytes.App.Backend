namespace Delobytes.App.Backend.Integrations.Contracts.Events;

/// <summary>
/// Published by Integrations once credentials are validated and the connection is waiting for its
/// Catalog.Channel.
/// </summary>
/// <remarks>
/// The event carries the channel identifier minted by Integrations, so Catalog can insert the row
/// without reporting anything back first. No synchronous call between the modules is involved.
/// </remarks>
public record ConnectionProvisioningStartedEvent
{
    /// <summary>Identifier of the connection that is being provisioned.</summary>
    public Guid ConnectionId { get; init; }

    /// <summary>Identifier Catalog must use for the new Channel row.</summary>
    public Guid ChannelId { get; init; }

    /// <summary>Template the channel belongs to.</summary>
    public Guid SystemChannelTemplateId { get; init; }

    /// <summary>Template code, e.g. <c>wildberries</c>; stored on Channel so Catalog needs no lookup.</summary>
    public string TemplateCode { get; init; } = default!;

    /// <summary>Display name of the channel card, e.g. <c>Ozon</c>.</summary>
    public string ChannelName { get; init; } = default!;
}
