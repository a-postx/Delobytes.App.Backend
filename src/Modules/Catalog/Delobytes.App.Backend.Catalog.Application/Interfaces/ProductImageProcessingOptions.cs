namespace Delobytes.App.Backend.Catalog.Application.Interfaces;

/// <summary>
/// Safety bounds applied before decoding an uploaded image.
/// </summary>
public sealed class ProductImageProcessingOptions
{
    /// <summary>Maximum accepted source width or height, in pixels.</summary>
    public int MaxSourceDimension { get; set; } = 10000;

    /// <summary>Maximum accepted source bitmap area, in pixels, guarding against decompression bombs.</summary>
    public long MaxSourcePixels { get; set; } = 25_000_000;
}
