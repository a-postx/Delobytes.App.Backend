using Delobytes.App.Backend.Catalog.Domain.Enums;

namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

/// <summary>
/// One row of the product list, read without materialising the product graph. The list renders a
/// card, one thumbnail and the identities of the channel links; the product's canonical barcodes,
/// packing units and full galleries belong to the card endpoint and are not loaded here.
/// </summary>
public sealed class ProductListRow
{
    /// <summary>Gets or sets the product identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the immutable product code issued by the numbering scheme.</summary>
    public string Code { get; set; } = default!;

    /// <summary>Gets or sets the seller's SKU.</summary>
    public string Sku { get; set; } = default!;

    /// <summary>Gets or sets the product name.</summary>
    public string Name { get; set; } = default!;

    /// <summary>Gets or sets the product description.</summary>
    public string? Description { get; set; }

    /// <summary>Gets or sets the lifecycle status.</summary>
    public ProductStatus Status { get; set; }

    /// <summary>Gets or sets the creation moment.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the last modification moment; null for a never-edited product.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }

    /// <summary>Gets or sets the archival moment; null while the product is not archived.</summary>
    public DateTimeOffset? ArchivedAt { get; set; }

    /// <summary>Gets or sets the moment deletion was requested; null when it was not.</summary>
    public DateTimeOffset? DeletionRequestedAt { get; set; }

    /// <summary>Gets or sets the moment the product was soft-deleted; null while it still exists.</summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the product has at least one active work rate.
    /// Populated only when the caller asked for work rate coverage.
    /// </summary>
    public bool HasActiveWorkRate { get; set; }

    /// <summary>
    /// Gets or sets the first uploaded canonical thumbnail, ordered by display order. Null when the
    /// product has no rendered thumbnail; the other size variants are never read for the list.
    /// </summary>
    public ProductListPhotoRow? Thumbnail { get; set; }

    /// <summary>Gets or sets the identities of the product's channel links.</summary>
    public List<ProductListChannelLinkRow> ChannelLinks { get; set; } = new();
}
