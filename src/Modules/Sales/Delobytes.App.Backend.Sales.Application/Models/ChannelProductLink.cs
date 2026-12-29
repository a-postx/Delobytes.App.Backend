namespace Delobytes.App.Backend.Sales.Application.Models;

/// <summary>
/// The catalogue link resolved for a channel product: the channel product identifier and the
/// catalogue product it belongs to.
/// </summary>
public sealed record ChannelProductLink(Guid ChannelProductId, Guid ProductId);
