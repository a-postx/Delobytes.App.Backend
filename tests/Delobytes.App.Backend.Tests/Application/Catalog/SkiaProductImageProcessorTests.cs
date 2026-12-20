using System;
using System.Linq;
using Delobytes.App.Backend.Catalog.Application.Interfaces;
using Delobytes.App.Backend.Catalog.Infrastructure.Imaging;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace Delobytes.App.Backend.Tests.Application.Catalog;

/// <summary>
/// Tests for the SkiaSharp image pipeline: supported formats, scaling bounds, decompression-bomb
/// guards and WebP output integrity.
/// </summary>
public class SkiaProductImageProcessorTests
{
    [Theory]
    [InlineData(SKEncodedImageFormat.Png, 3200, 1600, 1600, 800, 400, 200)]
    [InlineData(SKEncodedImageFormat.Jpeg, 1200, 2400, 800, 1600, 200, 400)]
    [InlineData(SKEncodedImageFormat.Png, 300, 200, 300, 200, 300, 200)]
    public void Process_ScalesEachVariantWithinItsBounds(
        SKEncodedImageFormat format,
        int width,
        int height,
        int expectedLargeWidth,
        int expectedLargeHeight,
        int expectedThumbnailWidth,
        int expectedThumbnailHeight)
    {
        SkiaProductImageProcessor processor = BuildProcessor();
        byte[] source = CreateImage(width, height, format);

        ImageProcessingResult result = Process(processor, source, 1600, 400, 82);

        result.Large.Width.Should().Be(expectedLargeWidth);
        result.Large.Height.Should().Be(expectedLargeHeight);
        result.Thumbnail.Width.Should().Be(expectedThumbnailWidth);
        result.Thumbnail.Height.Should().Be(expectedThumbnailHeight);
    }

    [Fact]
    public void Process_ProducesValidWebPWithContentHashes()
    {
        SkiaProductImageProcessor processor = BuildProcessor();

        ImageProcessingResult result = Process(processor, CreateImage(800, 600, SKEncodedImageFormat.Png), 1600, 400, 82);

        AssertValidWebP(result.Large.Bytes, 800, 600);
        AssertValidWebP(result.Thumbnail.Bytes, 400, 300);

        result.Large.ContentHash.Should().MatchRegex("^[0-9a-f]{64}$");
        result.Thumbnail.ContentHash.Should().MatchRegex("^[0-9a-f]{64}$");
        result.Large.ContentHash.Should().NotBe(result.Thumbnail.ContentHash);
    }

    [Fact]
    public void Process_AcceptsWebPInput()
    {
        SkiaProductImageProcessor processor = BuildProcessor();
        byte[] webp = CreateImage(640, 480, SKEncodedImageFormat.Webp);

        ImageProcessingResult result = Process(processor, webp, 1600, 400, 82);

        result.Large.Width.Should().Be(640);
        result.Large.Height.Should().Be(480);
        result.Thumbnail.Width.Should().Be(400);
        result.Thumbnail.Height.Should().Be(300);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
    public void Process_InvalidBytes_ThrowsInvalidImageException(byte[] content)
    {
        SkiaProductImageProcessor processor = BuildProcessor();

        Action act = () => Process(processor, content, 1600, 400, 82);

        act.Should().Throw<InvalidImageException>();
    }

    [Fact]
    public void Process_UnsupportedFormat_ThrowsInvalidImageException()
    {
        SkiaProductImageProcessor processor = BuildProcessor();
        byte[] gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==");

        Action act = () => Process(processor, gif, 1600, 400, 82);

        act.Should().Throw<InvalidImageException>();
    }

    [Fact]
    public void Process_SourcePixelsExceedLimit_ThrowsInvalidImageException()
    {
        SkiaProductImageProcessor processor = BuildProcessor(new ProductImageProcessingOptions
        {
            MaxSourceDimension = 10000,
            MaxSourcePixels = 100,
        });

        Action act = () => Process(processor, CreateImage(20, 20, SKEncodedImageFormat.Png), 1600, 400, 82);

        act.Should().Throw<InvalidImageException>();
    }

    [Fact]
    public void Process_SourceDimensionExceedsLimit_ThrowsInvalidImageException()
    {
        SkiaProductImageProcessor processor = BuildProcessor(new ProductImageProcessingOptions
        {
            MaxSourceDimension = 15,
            MaxSourcePixels = 100000,
        });

        Action act = () => Process(processor, CreateImage(20, 10, SKEncodedImageFormat.Png), 1600, 400, 82);

        act.Should().Throw<InvalidImageException>();
    }

    [Theory]
    [InlineData(0, 400, 82)]
    [InlineData(1600, 0, 82)]
    [InlineData(1600, 400, -1)]
    [InlineData(1600, 400, 101)]
    public void Process_InvalidParameters_ThrowsArgumentOutOfRange(int large, int thumbnail, int quality)
    {
        SkiaProductImageProcessor processor = BuildProcessor();

        Action act = () => Process(processor, CreateImage(10, 10, SKEncodedImageFormat.Png), large, thumbnail, quality);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Process_AppliesExifOrientation()
    {
        SkiaProductImageProcessor processor = BuildProcessor();
        byte[] jpeg = CreateTwoColorImageWithOrientation(SKEncodedOrigin.RightTop);

        ImageProcessingResult result = Process(processor, jpeg, 100, 100, 90);

        result.Large.Width.Should().Be(10);
        result.Large.Height.Should().Be(20);

        using SKBitmap oriented = SKBitmap.Decode(result.Large.Bytes);
        oriented.Should().NotBeNull();
        // The source is 20x10: red on the left half, blue on the right half. Orientation RightTop is
        // a 90-degree clockwise rotation, so red ends up on top and blue on the bottom.
        SKColor top = oriented.GetPixel(5, 4);
        SKColor bottom = oriented.GetPixel(5, 15);

        top.Red.Should().BeGreaterThan(top.Blue);
        bottom.Blue.Should().BeGreaterThan(bottom.Red);
    }

    private static byte[] CreateTwoColorImageWithOrientation(SKEncodedOrigin origin)
    {
        using SKBitmap bitmap = new SKBitmap(20, 10);
        using SKCanvas sourceCanvas = new SKCanvas(bitmap);
        using SKPaint redPaint = new SKPaint { Color = SKColors.Red };
        using SKPaint bluePaint = new SKPaint { Color = SKColors.Blue };
        sourceCanvas.DrawRect(new SKRect(0, 0, 10, 10), redPaint);
        sourceCanvas.DrawRect(new SKRect(10, 0, 20, 10), bluePaint);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, 100);
        byte[] jpeg = data.ToArray();

        List<byte> payload = new List<byte>();
        payload.AddRange(System.Text.Encoding.ASCII.GetBytes("Exif"));
        payload.AddRange(new byte[] { 0, 0 });
        payload.AddRange(new byte[] { 0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00 });
        payload.AddRange(new byte[] { 0x01, 0x00 });
        payload.AddRange(new byte[] { 0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)origin, 0x00, 0x00, 0x00 });
        payload.AddRange(new byte[] { 0x00, 0x00, 0x00, 0x00 });

        int segmentLength = payload.Count + 2;

        using System.IO.MemoryStream output = new System.IO.MemoryStream();
        output.Write(new byte[] { 0xFF, 0xD8 });
        output.Write(new byte[] { 0xFF, 0xE1 });
        output.Write(new byte[] { (byte)(segmentLength >> 8), (byte)(segmentLength & 0xFF) });
        output.Write(payload.ToArray());
        output.Write(jpeg, 2, jpeg.Length - 2);

        return output.ToArray();
    }

    private static SkiaProductImageProcessor BuildProcessor(ProductImageProcessingOptions? options = null)
    {
        return new SkiaProductImageProcessor(options ?? new ProductImageProcessingOptions());
    }

    private static ImageProcessingResult Process(
        SkiaProductImageProcessor processor,
        byte[] content,
        int largeMaxDimension,
        int thumbnailMaxDimension,
        int quality)
    {
        using MemoryStream stream = new MemoryStream(content, writable: false);
        return processor.Process(stream, largeMaxDimension, thumbnailMaxDimension, quality);
    }

    private static void AssertValidWebP(byte[] bytes, int expectedWidth, int expectedHeight)
    {
        bytes.Length.Should().BeGreaterThan(12);
        System.Text.Encoding.ASCII.GetString(bytes, 0, 4).Should().Be("RIFF");
        System.Text.Encoding.ASCII.GetString(bytes, 8, 4).Should().Be("WEBP");

        using SKCodec codec = SKCodec.Create(new System.IO.MemoryStream(bytes));
        codec.Should().NotBeNull();
        codec.Info.Width.Should().Be(expectedWidth);
        codec.Info.Height.Should().Be(expectedHeight);
        codec.EncodedFormat.Should().Be(SKEncodedImageFormat.Webp);
    }

    private static byte[] CreateImage(int width, int height, SKEncodedImageFormat format)
    {
        using SKBitmap bitmap = new SKBitmap(width, height);
        using SKCanvas canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(0x22, 0x44, 0x88));

        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(format, 90);
        data.Should().NotBeNull();

        return data!.ToArray();
    }
}
