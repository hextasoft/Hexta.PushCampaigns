using Hexta.PushCampaigns.AspNetCore.Internal;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.SkiaSharp;
using SkiaSharp;

namespace Hexta.PushCampaigns.AspNetCore.Tests;

public sealed class ImageInspectorTests
{
    private static byte[] Encode(SKEncodedImageFormat format, int width, int height, int quality = 90)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.SkyBlue);
        }

        using var data = bitmap.Encode(format, quality);
        return data.ToArray();
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png, "image/png", ".png")]
    [InlineData(SKEncodedImageFormat.Jpeg, "image/jpeg", ".jpg")]
    [InlineData(SKEncodedImageFormat.Webp, "image/webp", ".webp")]
    public void Type_and_size_come_from_the_header(SKEncodedImageFormat format, string type, string extension)
    {
        var info = ImageInspector.Inspect(Encode(format, 1024, 512));
        Assert.Equal(new ImageInfo(type, extension, 1024, 512), info);
    }

    [Fact]
    public void Lossless_webp_is_read()
    {
        using var bitmap = new SKBitmap(300, 150);
        using var data = bitmap.Encode(SKEncodedImageFormat.Webp, 100);
        Assert.Equal((300, 150), (ImageInspector.Inspect(data.ToArray())!.Width, ImageInspector.Inspect(data.ToArray())!.Height));
    }

    [Theory]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 })]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF })]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 })]
    [InlineData(new byte[0])]
    public void Anything_else_is_not_a_picture(byte[] bytes) => Assert.Null(ImageInspector.Inspect(bytes));

    [Fact]
    public async Task Processor_fills_crops_and_fits_the_size()
    {
        var processor = new SkiaSharpPushImageProcessor();
        var options = new ImageOptions();
        var input = Encode(SKEncodedImageFormat.Png, 800, 1200);

        var output = await processor.ProcessAsync(new PushImageFile(input, "image/png", 800, 1200), options, TestContext.Current.CancellationToken);

        Assert.Equal(("image/jpeg", 1024, 512), (output.ContentType, output.Width, output.Height));
        Assert.Equal(new ImageInfo("image/jpeg", ".jpg", 1024, 512), ImageInspector.Inspect(output.Content));
        Assert.True(output.Content.Length <= options.MaxBytes);
    }

    [Fact]
    public async Task Processor_refuses_what_it_cannot_read() =>
        await Assert.ThrowsAsync<CampaignValidationException>(() =>
            new SkiaSharpPushImageProcessor().ProcessAsync(new PushImageFile([1, 2, 3], "image/png", 1, 1), new ImageOptions(), TestContext.Current.CancellationToken));

    [Fact]
    public void Quality_steps_down_until_it_fits()
    {
        using var noise = new SKBitmap(1024, 512);
        var random = new Random(7);
        for (var y = 0; y < 512; y++)
        {
            for (var x = 0; x < 1024; x++)
            {
                noise.SetPixel(x, y, new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
            }
        }

        var best = SkiaSharpPushImageProcessor.EncodeWithinSize(noise, 82, 60, long.MaxValue);
        var fitted = SkiaSharpPushImageProcessor.EncodeWithinSize(noise, 82, 60, best.Length - 1);
        Assert.True(fitted.Length < best.Length);
    }

    [Fact]
    public void Exif_orientation_turns_the_picture()
    {
        using var portrait = new SKBitmap(100, 200);
        using var turned = SkiaSharpPushImageProcessorAccess.Orient(portrait, SKEncodedOrigin.RightTop);
        Assert.Equal((200, 100), (turned.Width, turned.Height));
    }
}

/// <summary>Reaches the processor's orientation step through a decoded picture with an EXIF tag.</summary>
internal static class SkiaSharpPushImageProcessorAccess
{
    public static SKBitmap Orient(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        var method = typeof(SkiaSharpPushImageProcessor).GetMethod("ApplyOrientation", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        return (SKBitmap)method.Invoke(null, [bitmap, origin])!;
    }
}
