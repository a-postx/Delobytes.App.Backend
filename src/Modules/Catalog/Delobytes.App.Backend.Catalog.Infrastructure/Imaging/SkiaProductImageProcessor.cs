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
        Stream source,
        int largeMaxDimension,
        int thumbnailMaxDimension,
        int quality)
    {
        if (source is null)
        {
            throw new ArgumentNullException(nameof(source));
        }

        if (!source.CanSeek)
        {
            throw new ArgumentException("Поток изображения должен поддерживать позиционирование.", nameof(source));
        }

        if (source.Length == 0)
        {
            throw new InvalidImageException("Файл пуст.");
        }

        if (largeMaxDimension <= 0 || thumbnailMaxDimension <= 0 || quality is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(largeMaxDimension), "Некорректные параметры обработки изображения.");
        }

        using SKCodec? codec = SKCodec.Create(source);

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

        using SKBitmap decoded = DecodeScaled(codec, largeMaxDimension);

        SKBitmap? largeBitmap = CreateVariant(decoded, codec.EncodedOrigin, largeMaxDimension);
        try
        {
            SKBitmap largeSource = largeBitmap ?? decoded;
            ProcessedImage large = EncodeVariant(largeSource, quality);

            SKBitmap? thumbnailBitmap = CreateVariant(largeSource, SKEncodedOrigin.TopLeft, thumbnailMaxDimension);
            try
            {
                ProcessedImage thumbnail = EncodeVariant(thumbnailBitmap ?? largeSource, quality);

                return new ImageProcessingResult
                {
                    Large = large,
                    Thumbnail = thumbnail,
                };
            }
            finally
            {
                thumbnailBitmap?.Dispose();
            }
        }
        finally
        {
            largeBitmap?.Dispose();
        }
    }

    private static SKBitmap DecodeScaled(SKCodec codec, int maxDimension)
    {
        SKImageInfo sourceInfo = codec.Info;
        int longestSide = Math.Max(sourceInfo.Width, sourceInfo.Height);
        SKImageInfo decodeInfo = sourceInfo;

        if (longestSide > maxDimension)
        {
            float desiredScale = (float)maxDimension / longestSide;
            SKSizeI scaledSize = codec.GetScaledDimensions(desiredScale);

            // JPEG decodes at DCT steps (n/8) and Skia rounds down, so the largest step that still
            // covers the target is searched to avoid upscaling the decoded bitmap afterwards.
            if (Math.Max(scaledSize.Width, scaledSize.Height) < maxDimension)
            {
                scaledSize = FindSmallestCoveringSize(codec, desiredScale, maxDimension);
            }

            decodeInfo = sourceInfo.WithSize(scaledSize);
        }

        SKBitmap? decoded = SKBitmap.Decode(codec, decodeInfo);

        if (decoded is null)
        {
            throw new InvalidImageException("Не удалось декодировать изображение.");
        }

        return decoded;
    }

    private static SKSizeI FindSmallestCoveringSize(SKCodec codec, float desiredScale, int requiredLongestSide)
    {
        float low = desiredScale;
        float high = 1f;
        SKSizeI best = new SKSizeI(codec.Info.Width, codec.Info.Height);

        for (int i = 0; i < 12; i++)
        {
            float middle = (low + high) / 2f;
            SKSizeI candidate = codec.GetScaledDimensions(middle);

            if (Math.Max(candidate.Width, candidate.Height) >= requiredLongestSide)
            {
                high = middle;
                best = candidate;
            }
            else
            {
                low = middle;
            }
        }

        return best;
    }

    private static ProcessedImage EncodeVariant(SKBitmap source, int quality)
    {
        using SKImage image = SKImage.FromBitmap(source);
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
            Width = source.Width,
            Height = source.Height,
        };
    }

    /// <summary>
    /// Applies EXIF orientation and bounds the longest side in a single draw pass. Returns
    /// <see langword="null"/> when the source already satisfies both (no copy needed).
    /// </summary>
    private static SKBitmap? CreateVariant(SKBitmap source, SKEncodedOrigin origin, int maxDimension)
    {
        bool swapAxes = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int orientedWidth = swapAxes ? source.Height : source.Width;
        int orientedHeight = swapAxes ? source.Width : source.Height;
        int longestSide = Math.Max(orientedWidth, orientedHeight);
        bool resize = longestSide > maxDimension;

        if (!resize && origin == SKEncodedOrigin.TopLeft)
        {
            return null;
        }

        float scale = resize ? (float)maxDimension / longestSide : 1f;
        int width = Math.Max(1, (int)Math.Round(orientedWidth * scale));
        int height = Math.Max(1, (int)Math.Round(orientedHeight * scale));

        SKBitmap target = new SKBitmap(width, height, source.ColorType, source.AlphaType);
        using SKCanvas canvas = new SKCanvas(target);
        using SKPaint paint = new SKPaint { IsAntialias = true };
        SKSamplingOptions sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

        // Matrices map destination pixels back to the source bitmap, which is what SKCanvas.SetMatrix
        // expects: the destination of a rotated photo is the source rotated by the EXIF orientation.
        SKMatrix matrix = GetOrientationMatrix(origin, source.Width, source.Height);
        canvas.SetMatrix(matrix);

        if (resize)
        {
            canvas.Scale(scale, scale);
        }

        canvas.DrawBitmap(source, 0, 0, sampling, paint);

        return target;
    }

    private static SKMatrix GetOrientationMatrix(SKEncodedOrigin origin, int width, int height)
    {
        return origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, -1, height, -1, 0, width, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, 1, 0, -1, 0, width, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, -1, height, 1, 0, 0, 0, 0, 1),
            _ => SKMatrix.Identity,
        };
    }
}
