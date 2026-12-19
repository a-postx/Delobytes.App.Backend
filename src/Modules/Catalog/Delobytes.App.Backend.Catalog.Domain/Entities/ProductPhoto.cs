using Delobytes.App.Backend.Catalog.Domain.Enums;
using Delobytes.App.Backend.Contracts.Interfaces;

namespace Delobytes.App.Backend.Catalog.Domain.Entities;

/// <summary>
/// A single size variant of a photo in the product's own gallery, stored in Object Storage.
/// One marketplace photo yields two rows: "thumbnail" and "large".
/// </summary>
/// <remarks>
/// Canonical-only: rows are written when the product is created from a card and never by a later
/// import. A channel's gallery lives on <see cref="ChannelProductPhoto"/>; the absence of
/// <c>ChannelId</c> here is what keeps the two sets apart.
/// </remarks>
public class ProductPhoto : ITenantScoped, IAuditableEntity, IRowVersionedEntity, IPhotoRow
{
    /// <summary>The size variant the product list renders.</summary>
    public const string ThumbnailSizeVariant = "thumbnail";

    /// <summary>The size variant the product card gallery renders.</summary>
    public const string LargeSizeVariant = "large";

    public Guid Id { get; set; }

    public Guid ProductId { get; set; }

    /// <summary>
    /// Stable identity of the logical photo shared by its size variants. Unlike
    /// <see cref="DisplayOrder"/> it is never renumbered or reused.
    /// </summary>
    public Guid GroupId { get; set; }

    /// <summary>Position among the product's photos, 1-based; shared by both size variants.</summary>
    public int DisplayOrder { get; set; }

    /// <summary>"thumbnail" or "large".</summary>
    public string SizeVariant { get; set; } = default!;

    /// <summary>Object key, content-addressed: product-photos/{tenantId:N}/{productId:N}/{contentHash}.webp</summary>
    public string StorageKey { get; set; } = default!;

    /// <summary>
    /// SHA-256 of the stored bytes, lowercase hex.
    /// </summary>
    public string? ContentHash { get; set; }

    public string OriginalFileName { get; set; } = default!;

    public string ContentType { get; set; } = default!;

    public long SizeBytes { get; set; }

    public int? Width { get; set; }

    public int? Height { get; set; }

    public ProductPhotoStatus Status { get; set; } = ProductPhotoStatus.Pending;

    /// <summary>Source marketplace, e.g. "Wildberries".</summary>
    public string Source { get; set; } = default!;

    /// <summary>Slot key within the canonical gallery, "{DisplayOrder}_{SizeVariant}".</summary>
    public string ExternalId { get; set; } = default!;

    public string? ErrorMessage { get; set; }

    public DateTimeOffset? LastCheckedAt { get; set; }

    public DateTimeOffset? RemovedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? CreatedByUserId { get; set; }

    public Guid? UpdatedByUserId { get; set; }

    public uint RowVersion { get; set; }

    public Product Product { get; set; } = default!;
}
