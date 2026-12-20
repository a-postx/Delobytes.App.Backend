namespace Delobytes.App.Backend.Catalog.Application.Interfaces;

/// <summary>
/// Decodes a user-supplied image and produces the WebP variants stored in the product gallery.
/// </summary>
public interface IImageProcessor
{
    /// <summary>
    /// Decodes the source image (JPEG, PNG or WebP), applies EXIF orientation, strips metadata and
    /// encodes the large and thumbnail WebP variants.
    /// </summary>
    /// <param name="source">Seekable stream with the uploaded file contents.</param>
    /// <param name="largeMaxDimension">Maximum long side of the large variant, in pixels.</param>
    /// <param name="thumbnailMaxDimension">Maximum long side of the thumbnail variant, in pixels.</param>
    /// <param name="quality">WebP quality (0-100).</param>
    /// <returns>Both encoded variants with content hashes and dimensions.</returns>
    /// <exception cref="InvalidImageException">The stream does not contain a supported image.</exception>
    public ImageProcessingResult Process(
        Stream source,
        int largeMaxDimension,
        int thumbnailMaxDimension,
        int quality);
}
