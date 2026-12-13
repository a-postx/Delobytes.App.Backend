namespace Delobytes.App.Backend.Catalog.Application.Interfaces.Repositories;

/// <summary>
/// A canonical gallery photo of a listed product, reduced to the single thumbnail the list renders.
/// </summary>
public sealed class ProductListPhotoRow
{
    /// <summary>Gets or sets the parent product identifier used to attach the row.</summary>
    public Guid ProductId { get; set; }

    /// <summary>Gets or sets the photo identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the position in the gallery.</summary>
    public int DisplayOrder { get; set; }

    /// <summary>Gets or sets the size variant; the list only reads thumbnails.</summary>
    public string SizeVariant { get; set; } = default!;

    /// <summary>Gets or sets the object storage key; the public URL is built by the caller.</summary>
    public string StorageKey { get; set; } = default!;

    /// <summary>Gets or sets the rendered width, when known.</summary>
    public int? Width { get; set; }

    /// <summary>Gets or sets the rendered height, when known.</summary>
    public int? Height { get; set; }
}
