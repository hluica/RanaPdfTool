using RanaPdfTool.Models;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Services.Imaging;

/// <summary>Entry point for header-only image inspection.</summary>
internal static class ImageHeaderReader
{
    private const double FALLBACK_DPI = 72d;
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static ImageMetadata Read(string imagePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(imagePath);

        using var stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
        Span<byte> signature = stackalloc byte[8];
        int read = HeaderIo.ReadFully(stream, signature);

        if (read >= 3 && signature[0] == 0xFF && signature[1] == 0xD8 && signature[2] == 0xFF)
        {
            stream.Position = 0;
            return JpegHeaderReader.Read(stream);
        }

        if (read == 8 && signature.SequenceEqual(PngSignature))
        {
            stream.Position = 0;
            return PngHeaderReader.Read(stream);
        }

        stream.Position = 0;
        return ReadOtherFormat(stream);
    }

    public static string? GetExtension(IImageFormat? format)
    {
        if (format is null)
            return null;

        // ImageSharp lists "bm" first for BMP; the conventional extension is "bmp".
        if (string.Equals(format.Name, "BMP", StringComparison.OrdinalIgnoreCase))
            return "bmp";
        if (string.Equals(format.Name, "JPEG", StringComparison.OrdinalIgnoreCase))
            return "jpg";

        string? extension = format.FileExtensions.FirstOrDefault();
        return string.IsNullOrWhiteSpace(extension) ? null : extension.TrimStart('.').ToLowerInvariant();
    }

    private static ImageMetadata ReadOtherFormat(Stream stream)
    {
        var info = Image.Identify(stream) ?? throw new InvalidImageContentException("The image format could not be identified.");
        string extension = GetExtension(info.Metadata.DecodedImageFormat)
            ?? throw new InvalidImageContentException("The image format does not expose a file extension.");
        int orientation = GetExifOrientation(info.Metadata.ExifProfile);
        bool hasAlpha = info.PixelType.AlphaRepresentation != PixelAlphaRepresentation.None;
        return new ImageMetadata(info.Width, info.Height, orientation, FALLBACK_DPI, extension, hasAlpha);
    }

    private static int GetExifOrientation(ExifProfile? profile)
    {
        if (profile is null || !profile.TryGetValue(ExifTag.Orientation, out var value))
            return 1;
        object? raw = value?.GetValue();
        return raw switch
        {
            ushort u when u is >= 1 and <= 8 => u,
            short s when s is >= 1 and <= 8 => s,
            int i when i is >= 1 and <= 8 => i,
            uint ui when ui is >= 1 and <= 8 => (int)ui,
            _ => 1,
        };
    }
}
