namespace Delobytes.App.Backend.Catalog.Application.Interfaces;

/// <summary>An encoded size variant of a processed image.</summary>
public sealed class ProcessedImage
{
    /// <summary>Gets or sets the WebP bytes.</summary>
    public byte[] Bytes { get; set; } = Array.Empty<byte>();

    /// <summary>Gets or sets the lowercase hex SHA-256 of <see cref="Bytes"/>.</summary>
    public string ContentHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the rendered width in pixels.</summary>
    public int Width { get; set; }

    /// <summary>Gets or sets the rendered height in pixels.</summary>
    public int Height { get; set; }
}

/// <summary>The large and thumbnail variants produced from one uploaded image.</summary>
public sealed class ImageProcessingResult
{
    /// <summary>Gets or sets the large variant.</summary>
    public ProcessedImage Large { get; set; } = new ProcessedImage();

    /// <summary>Gets or sets the thumbnail variant.</summary>
    public ProcessedImage Thumbnail { get; set; } = new ProcessedImage();
}

/// <summary>Raised when the uploaded bytes cannot be decoded as a supported image.</summary>
public sealed class InvalidImageException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="InvalidImageException"/> class.
    /// </summary>
    /// <param name="message">Reason the image was rejected.</param>
    public InvalidImageException(string message)
        : base(message)
    {
    }
}
