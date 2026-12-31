using System.Runtime.InteropServices;

using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Xobject;

using RanaPdfTool.Models;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Extraction;

internal sealed record ImageExportResult(byte[] Bytes, string Extension, string? Warning);

internal static class PdfImageEncoder
{
    public static byte[] EncodeJpeg(DecodedPixels pixels, int quality)
    {
        using var image = new Image<Rgb24>(pixels.Width, pixels.Height);
        byte[] rgba = pixels.Rgba;
        for (int y = 0; y < pixels.Height; y++)
        {
            for (int x = 0; x < pixels.Width; x++)
            {
                int offset = (y * pixels.Width + x) * 4;
                int alpha = rgba[offset + 3];
                image[x, y] = new Rgb24(
                    CompositeOnWhite(rgba[offset], alpha),
                    CompositeOnWhite(rgba[offset + 1], alpha),
                    CompositeOnWhite(rgba[offset + 2], alpha));
            }
        }

        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream, new JpegEncoder { Quality = Math.Clamp(quality, 1, 100) });
        return stream.ToArray();
    }

    public static byte[] EncodePng(DecodedPixels pixels)
    {
        var pixelsSpan = MemoryMarshal.Cast<byte, Rgba32>(pixels.Rgba.AsSpan());
        using Image<Rgba32> image = Image.LoadPixelData<Rgba32>(pixelsSpan, pixels.Width, pixels.Height);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    /// <summary>out = round(alpha * color + (1 - alpha) * 255), alpha normalized to 0..1.</summary>
    private static byte CompositeOnWhite(byte color, int alpha)
    {
        double a = alpha / 255.0;
        return (byte)Math.Clamp((int)Math.Round(a * color + (1 - a) * 255, MidpointRounding.AwayFromZero), 0, 255);
    }
}

internal static class PdfImageExporter
{
    public static ImageExportResult Export(PdfStream stream, PdfResources? resources, ExtractServiceOptions options)
    {
        bool rawMode = options.Raw;
        bool identityDecode = PdfImageDecoder.IsIdentityDecode(stream);
        bool hasMask = PdfImageDecoder.HasAlphaMask(stream);
        bool isDct = IsLastFilter(stream, PdfName.DCTDecode);

        byte[] rawBytes = new PdfImageXObject(stream).GetImageBytes();

        if (rawMode)
        {
            if (!hasMask && identityDecode)
            {
                return ResolveRawExport(stream, rawBytes);
            }

            if (!PdfImageDecoder.TryDecodeRaw(stream, resources, out DecodedPixels pixels)
                && !PdfImageDecoder.TryDecodeWithImageSharp(stream, resources, out pixels))
            {
                throw new InvalidOperationException("The image could not be decoded to apply its mask or /Decode mapping.");
            }

            return new ImageExportResult(PdfImageEncoder.EncodePng(pixels), "png", null);
        }

        if (isDct && identityDecode && !hasMask && IsJpeg(rawBytes))
            return new ImageExportResult(rawBytes, "jpg", null);

        if (!PdfImageDecoder.TryDecodeRaw(stream, resources, out DecodedPixels decoded)
            && !PdfImageDecoder.TryDecodeWithImageSharp(stream, resources, out decoded))
        {
            throw new InvalidOperationException("The image could not be decoded or converted to JPEG.");
        }

        return new ImageExportResult(PdfImageEncoder.EncodeJpeg(decoded, options.Quality), "jpg", null);
    }

    private static ImageExportResult ResolveRawExport(PdfStream stream, byte[] rawBytes)
    {
        string? iTextExtension = null;
        try
        {
            iTextExtension = new PdfImageXObject(stream).IdentifyImageFileExtension();
        }
        catch
        {
            iTextExtension = null;
        }

        iTextExtension = NormalizeExtension(iTextExtension);
        string? sniffed = SniffExtension(rawBytes);

        if (iTextExtension != null && MatchesBytes(iTextExtension, rawBytes, sniffed))
            return new ImageExportResult(rawBytes, iTextExtension, null);

        if (sniffed != null)
            return new ImageExportResult(rawBytes, sniffed, null);

        return new ImageExportResult(rawBytes, "dat", "Image format could not be identified; wrote the raw image bytes as .dat.");
    }

    private static bool IsLastFilter(PdfStream stream, PdfName expected)
    {
        PdfObject? filter = stream.Get(PdfName.Filter);
        if (filter is PdfName single)
            return expected.Equals(single);
        if (filter is PdfArray array && array.Size() > 0)
            return expected.Equals(array.GetAsName(array.Size() - 1));
        return false;
    }

    private static string? NormalizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return null;
        string value = extension.Trim().TrimStart('.').ToLowerInvariant();
        return value switch
        {
            "jpeg" => "jpg",
            "tiff" => "tif",
            "" => null,
            _ => value
        };
    }

    private static string? SniffExtension(byte[] bytes)
    {
        if (bytes.Length == 0)
            return null;
        try
        {
            var format = Image.DetectFormat(bytes);
            if (format != null)
            {
                string? extension = format.FileExtensions.FirstOrDefault();
                return NormalizeExtension(extension);
            }
        }
        catch
        {
            // ignored: caller falls back to .dat
        }

        return null;
    }

    private static bool MatchesBytes(string extension, byte[] bytes, string? sniffed)
    {
        switch (extension)
        {
            case "jpg":
                return IsJpeg(bytes) || sniffed == "jpg";
            case "png":
                return sniffed == "png" || HasPrefix(bytes, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            case "tif":
                return sniffed == "tif" || HasPrefix(bytes, [0x49, 0x49, 0x2A, 0x00]) || HasPrefix(bytes, [0x4D, 0x4D, 0x00, 0x2A]);
            case "jp2":
                return sniffed == "jp2" || HasPrefix(bytes, [0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20]) || HasPrefix(bytes, [0xFF, 0x4F, 0xFF, 0x51]);
            case "jbig2":
                return true;
            default:
                return sniffed == extension;
        }
    }

    private static bool IsJpeg(byte[] bytes) => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    private static bool HasPrefix(byte[] bytes, byte[] prefix)
    {
        if (bytes.Length < prefix.Length)
            return false;
        for (int i = 0; i < prefix.Length; i++)
        {
            if (bytes[i] != prefix[i])
                return false;
        }

        return true;
    }
}
