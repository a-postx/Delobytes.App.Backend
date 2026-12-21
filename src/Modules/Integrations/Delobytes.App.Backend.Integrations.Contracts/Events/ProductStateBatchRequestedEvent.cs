using Delobytes.App.Backend.Integrations.Contracts.Models;

namespace Delobytes.App.Backend.Integrations.Contracts.Events;

/// <summary>
/// Published by Integrations.ProductsImportOrchestrator for each batch of product card states
/// (archive, trash, visibility). Consumed by Catalog.ChannelProductStateImporter, which updates
/// existing links only and never creates products.
/// </summary>
public record ProductStateBatchRequestedEvent
{
    /// <summary>
    /// Identifier of the JobRun that tracks this import.
    /// </summary>
    public Guid JobRunId { get; init; }

    /// <summary>
    /// Identifier of the Connection from which the states were read.
    /// </summary>
    public Guid ConnectionId { get; init; }

    /// <summary>
    /// Identifier of the Channel in Catalog module.
    /// </summary>
    public Guid ChannelId { get; init; }

    /// <summary>
    /// Batch of card states from the external marketplace.
    /// </summary>
    public List<ChannelProductState> States { get; init; } = new();
}
