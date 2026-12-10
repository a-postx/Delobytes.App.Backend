using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

/// <summary>
/// The lifecycle columns of a product, read without the card graph. The deletion status endpoint is
/// polled while a product waits for the Sales-side orders check, so it must not join photos,
/// barcodes, packing units and channel links on every poll to answer three values.
/// </summary>
public sealed class ProductDeletionState
{
    /// <summary>Gets or sets the product identifier.</summary>
    public Guid ProductId { get; set; }

    /// <summary>Gets or sets the current lifecycle status.</summary>
    public ProductStatus Status { get; set; }

    /// <summary>Gets or sets the moment deletion was requested; null when it was not.</summary>
    public DateTimeOffset? DeletionRequestedAt { get; set; }

    /// <summary>Gets or sets the moment the product was soft-deleted; null while it still exists.</summary>
    public DateTimeOffset? DeletedAt { get; set; }
}
