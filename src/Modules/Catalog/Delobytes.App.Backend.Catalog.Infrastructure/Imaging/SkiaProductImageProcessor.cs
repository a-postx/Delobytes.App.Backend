using System.Security.Cryptography;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using SkiaSharp;

namespace Delobytes.App.Backend.Catalog.Infrastructure.Imaging;

/// <summary>
/// SkiaSharp implementation of <see cref="IImageProcessor"/>. Decodes JPEG, PNG and WebP, applies
/// EXIF orientation, strips metadata by re-encoding pixels and produces both WebP variants.
/// </summary>
public sealed class SkiaProductImageProcessor : IImageProcessor
{
    private readonly ProductImageProcessingOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="SkiaProductImageProcessor"/> class.
    /// </summary>
    /// <param name="options">Safety bounds applied before decoding.</param>
    public SkiaProductImageProcessor(ProductImageProcessingOptions options)
    {
        _options = options;
    }

    /// <inheritdoc/>
    public ImageProcessingResult Process(
        byte[] source,
        int largeMaxDimension,
        int thumbnailMaxDimension,
        int quality)
    {
        if (source.Length == 0)
        {
            throw new InvalidImageException("Файл пуст.");
        }

        if (largeMaxDimension <= 0 || thumbnailMaxDimension <= 0 || quality is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(largeMaxDimension), "Некорректные параметры обработки изображения.");
        }

        using MemoryStream stream = new MemoryStream(source, writable: false);
        using SKCodec? codec = SKCodec.Create(stream);

        if (codec is null)
        {
            throw new InvalidImageException("Не удалось распознать изображение.");
        }

        if (codec.EncodedFormat != SKEncodedImageFormat.Jpeg
            && codec.EncodedFormat != SKEncodedImageFormat.Png
            && codec.EncodedFormat != SKEncodedImageFormat.Webp)
        {
            throw new InvalidImageException("Поддерживаются только JPEG, PNG и WebP.");
        }

        SKImageInfo info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0
            || info.Width > _options.MaxSourceDimension
            || info.Height > _options.MaxSourceDimension
            || (long)info.Width * info.Height > _options.MaxSourcePixels)
        {
            throw new InvalidImageException("Размеры изображения превышают допустимые пределы.");
        }

        using SKBitmap? decoded = SKBitmap.Decode(codec);
        if (decoded is null)
        {
            throw new InvalidImageException("Не удалось декодировать изображение.");
        }

        using SKBitmap oriented = ApplyOrientation(decoded, codec.EncodedOrigin);

        return new ImageProcessingResult
        {
            Large = EncodeVariant(oriented, largeMaxDimension, quality),
            Thumbnail = EncodeVariant(oriented, thumbnailMaxDimension, quality),
        };
    }

    private static ProcessedImage EncodeVariant(SKBitmap source, int maxDimension, int quality)
    {
        using SKBitmap resized = Resize(source, maxDimension);
        using SKImage image = SKImage.FromBitmap(resized);
        using SKData? data = image.Encode(SKEncodedImageFormat.Webp, quality);

        if (data is null)
        {
            throw new InvalidImageException("Не удалось сохранить изображение.");
        }

        byte[] bytes = data.ToArray();

        return new ProcessedImage
        {
            Bytes = bytes,
            ContentHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            Width = resized.Width,
            Height = resized.Height,
        };
    }

    private static SKBitmap Resize(SKBitmap source, int maxDimension)
    {
        int longestSide = Math.Max(source.Width, source.Height);

        if (longestSide <= maxDimension)
        {
            return source.Copy();
        }

        double scale = (double)maxDimension / longestSide;
        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale));

        SKBitmap target = new SKBitmap(width, height, source.ColorType, source.AlphaType);
        using SKCanvas canvas = new SKCanvas(target);
        using SKPaint paint = new SKPaint { IsAntialias = true };
        SKSamplingOptions sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

        canvas.DrawBitmap(source, new SKRect(0, 0, width, height), sampling, paint);

        return target;
    }

    private static SKBitmap ApplyOrientation(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft)
        {
            return source.Copy();
        }

        int w = source.Width;
        int h = source.Height;
        bool swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int width = swap ? h : w;
        int height = swap ? w : h;

        // Matrices map destination pixels back to the source bitmap, which is what SKCanvas.SetMatrix
        // expects: the destination of a rotated photo is the source rotated by the EXIF orientation.
        SKMatrix matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            _ => SKMatrix.Identity,
        };

        SKBitmap target = new SKBitmap(width, height, source.ColorType, source.AlphaType);
        using SKCanvas canvas = new SKCanvas(target);
        canvas.SetMatrix(matrix);
        canvas.DrawBitmap(source, 0, 0, SKSamplingOptions.Default, null);

        return target;
    }
}
