using System.Buffers.Binary;

namespace Hexta.PushCampaigns.AspNetCore.Internal;

/// <summary>What a picture's header says.</summary>
internal sealed record ImageInfo(string ContentType, string Extension, int Width, int Height);

/// <summary>
/// Reads a picture's type from its signature (never the file name or the browser's content type) and its size from
/// its header: JPEG, PNG and WebP only. No image library: the formats' headers are small and documented.
/// </summary>
internal static class ImageInspector
{
    public static ImageInfo? Inspect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 24 && bytes[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            // The first chunk is IHDR: width and height, big-endian, after the length and type.
            if (!bytes.Slice(12, 4).SequenceEqual("IHDR"u8))
            {
                return null;
            }

            return Sized("image/png", ".png", BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(16, 4)), BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(20, 4)));
        }

        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return Jpeg(bytes);
        }

        if (bytes.Length >= 30 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return WebP(bytes);
        }

        return null;
    }

    private static ImageInfo? Jpeg(ReadOnlySpan<byte> bytes)
    {
        var position = 2;
        while (position + 9 < bytes.Length)
        {
            if (bytes[position] != 0xFF)
            {
                return null;
            }

            var marker = bytes[position + 1];
            if (marker == 0xFF)
            {
                position++;
                continue;
            }

            // Markers without a length.
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                position += 2;
                continue;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(position + 2, 2));
            if (length < 2)
            {
                return null;
            }

            // Start of frame (any kind except the DHT, JPG and DAC markers that share the range).
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                var height = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(position + 5, 2));
                var width = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(position + 7, 2));
                return Sized("image/jpeg", ".jpg", width, height);
            }

            if (marker == 0xDA)
            {
                return null;
            }

            position += 2 + length;
        }

        return null;
    }

    private static ImageInfo? WebP(ReadOnlySpan<byte> bytes)
    {
        var chunk = bytes.Slice(12, 4);
        if (chunk.SequenceEqual("VP8 "u8))
        {
            // Lossy: a key frame starts with 9D 01 2A, then 14-bit width and height.
            if (bytes.Length < 30 || bytes[23] != 0x9D || bytes[24] != 0x01 || bytes[25] != 0x2A)
            {
                return null;
            }

            return Sized("image/webp", ".webp", BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(26, 2)) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(28, 2)) & 0x3FFF);
        }

        if (chunk.SequenceEqual("VP8L"u8))
        {
            // Lossless: signature 2F, then 14 bits of width-1 and 14 bits of height-1.
            if (bytes.Length < 25 || bytes[20] != 0x2F)
            {
                return null;
            }

            var bits = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(21, 4));
            return Sized("image/webp", ".webp", (int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }

        if (chunk.SequenceEqual("VP8X"u8))
        {
            // Extended: 24-bit width-1 and height-1.
            static int Read24(ReadOnlySpan<byte> value) => value[0] | (value[1] << 8) | (value[2] << 16);
            return Sized("image/webp", ".webp", Read24(bytes.Slice(24, 3)) + 1, Read24(bytes.Slice(27, 3)) + 1);
        }

        return null;
    }

    private static ImageInfo? Sized(string contentType, string extension, int width, int height) =>
        width is > 0 and <= 65_535 && height is > 0 and <= 65_535 ? new ImageInfo(contentType, extension, width, height) : null;
}
