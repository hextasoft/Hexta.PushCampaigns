using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;

namespace Hexta.PushCampaigns.Images.SkiaSharp;

/// <summary>
/// Makes every uploaded picture exactly <see cref="ImageOptions.TargetWidth"/> × <see cref="ImageOptions.TargetHeight"/>
/// (1024 × 512 by default, Android's big picture): turned the right way up from its EXIF orientation, scaled to fill
/// and centre-cropped, transparency flattened onto white, and saved as JPEG starting at
/// <see cref="ImageOptions.JpegQuality"/> and stepping down by 5 to <see cref="ImageOptions.MinJpegQuality"/> until it
/// fits <see cref="ImageOptions.MaxBytes"/>. Ported from ZippDrive's notification picture processor. Thread-safe.
/// </summary>
public sealed class SkiaSharpPushImageProcessor : IPushImageProcessor
{
    private static readonly SKSamplingOptions Sampling = new(SKCubicResampler.CatmullRom);

    /// <inheritdoc />
    public Task<PushImageFile> ProcessAsync(PushImageFile image, ImageOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        using var decoded = DecodeAutoOriented(image.Content)
            ?? throw new CampaignValidationException("The picture could not be read.");
        using var sized = decoded.Width == options.TargetWidth && decoded.Height == options.TargetHeight
            ? null
            : ResizeToCover(decoded, options.TargetWidth, options.TargetHeight, SKColors.White);
        var final = sized ?? Flatten(decoded);
        try
        {
            if (final.Width != options.TargetWidth || final.Height != options.TargetHeight)
            {
                throw new CampaignValidationException(FormattableString.Invariant(
                    $"The picture must be exactly {options.TargetWidth} × {options.TargetHeight} pixels (it came out {final.Width} × {final.Height})."));
            }

            var bytes = EncodeWithinSize(final, options.JpegQuality, options.MinJpegQuality, options.MaxBytes);
            if (bytes.Length > options.MaxBytes)
            {
                throw new CampaignValidationException(FormattableString.Invariant(
                    $"The picture is still larger than {options.MaxBytes / 1024} KB at the lowest quality; use a simpler picture."));
            }

            return Task.FromResult(new PushImageFile(bytes, "image/jpeg", final.Width, final.Height));
        }
        finally
        {
            if (sized is null)
            {
                final.Dispose();
            }
        }
    }

    /// <summary>Decodes and applies the EXIF orientation (SkiaSharp's decoder ignores it). Null when not a picture.</summary>
    internal static SKBitmap? DecodeAutoOriented(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return null;
        }

        using var decoded = SKBitmap.Decode(codec);
        return decoded is null ? null : ApplyOrientation(decoded, codec.EncodedOrigin);
    }

    /// <summary>Scales to fill (CSS "object-fit: cover") and centre-crops to exactly the size, over a background.</summary>
    internal static SKBitmap ResizeToCover(SKBitmap source, int width, int height, SKColor background)
    {
        var scale = Math.Max((float)width / source.Width, (float)height / source.Height);
        var scaledWidth = Math.Max(width, (int)Math.Ceiling(source.Width * scale));
        var scaledHeight = Math.Max(height, (int)Math.Ceiling(source.Height * scale));

        using var scaled = source.Resize(new SKImageInfo(scaledWidth, scaledHeight), Sampling)
            ?? throw new CampaignValidationException("The picture could not be resized.");

        var cropX = (scaledWidth - width) / 2;
        var cropY = (scaledHeight - height) / 2;
        var cropped = new SKBitmap(width, height);
        using var canvas = new SKCanvas(cropped);
        canvas.Clear(background);
        canvas.DrawBitmap(scaled, SKRect.Create(cropX, cropY, width, height), SKRect.Create(0, 0, width, height), Sampling);
        return cropped;
    }

    /// <summary>
    /// JPEG at the start quality, stepping down by 5 while it is larger than the limit and the quality is at least the
    /// minimum; the last attempt either way.
    /// </summary>
    internal static byte[] EncodeWithinSize(SKBitmap bitmap, int startQuality, int minQuality, long maxBytes)
    {
        var quality = startQuality;
        byte[] output;
        do
        {
            using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, quality)
                ?? throw new CampaignValidationException("The picture could not be saved as JPEG.");
            output = data.ToArray();
            if (output.Length <= maxBytes)
            {
                return output;
            }

            quality -= 5;
        }
        while (quality >= minQuality);

        return output;
    }

    /// <summary>A copy on white (JPEG has no transparency).</summary>
    private static SKBitmap Flatten(SKBitmap source)
    {
        var flat = new SKBitmap(source.Width, source.Height);
        using var canvas = new SKCanvas(flat);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(source, 0, 0, Sampling);
        return flat;
    }

    private static SKBitmap ApplyOrientation(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        var swaps = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = swaps ? bitmap.Height : bitmap.Width;
        var height = swaps ? bitmap.Width : bitmap.Height;

        var oriented = new SKBitmap(width, height);
        using var canvas = new SKCanvas(oriented);
        canvas.Clear(SKColors.Transparent);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: // mirrored
                canvas.Translate(width, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight: // 180°
                canvas.Translate(width, height);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft: // flipped
                canvas.Translate(0, height);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop: // transposed
                canvas.RotateDegrees(90);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.RightTop: // 90° clockwise
                canvas.Translate(width, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom: // transverse
                canvas.Translate(width, height);
                canvas.RotateDegrees(90);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.LeftBottom: // 90° counter-clockwise
                canvas.Translate(0, height);
                canvas.RotateDegrees(-90);
                break;
        }

        canvas.DrawBitmap(bitmap, 0, 0, Sampling);
        return oriented;
    }
}

/// <summary>Adds the SkiaSharp picture processor to <c>services.AddPushCampaigns()</c>.</summary>
public static class SkiaSharpImagesBuilderExtensions
{
    /// <summary>Processes every uploaded picture with SkiaSharp before it is stored.</summary>
    /// <param name="builder">The builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    public static PushCampaignsBuilder AddSkiaSharpImageProcessor(this PushCampaignsBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Singleton<IPushImageProcessor, SkiaSharpPushImageProcessor>());
        return builder;
    }
}
