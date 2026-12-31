using System.Runtime.InteropServices;

using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Xobject;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Extraction;

internal sealed class DecodedPixels
{
    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>Straight (non-premultiplied) RGBA bytes, four per pixel.</summary>
    public byte[] Rgba { get; init; } = [];
}

internal enum ImageColorKind
{
    Gray,
    Rgb,
    Cmyk,
    Indexed
}

internal sealed class ImageColorSpace
{
    public ImageColorKind Kind { get; init; }

    public int Components { get; init; }

    public int Hival { get; init; }

    public byte[]? PaletteRgb { get; init; }
}

/// <summary>
/// Decodes PDF image streams into straight RGBA pixels, applying /Decode, /SMask, /Mask
/// (color key and stencil). Raw filter chains are decoded from samples directly so that
/// Decode and CMYK/Indexed semantics are exact; other encodings fall back to iText + ImageSharp.
/// </summary>
internal static class PdfImageDecoder
{
    private const int MaxPixels = 64_000_000;

    public static bool IsIdentityDecode(PdfStream stream)
    {
        PdfArray? decode = stream.GetAsArray(PdfName.Decode);
        if (decode == null || decode.Size() == 0)
            return true;
        if (decode.Size() % 2 != 0)
            return false;

        for (int i = 0; i < decode.Size(); i += 2)
        {
            PdfNumber? low = decode.GetAsNumber(i);
            PdfNumber? high = decode.GetAsNumber(i + 1);
            if (low == null || high == null)
                return false;
            if (Math.Abs(low.DoubleValue()) > 1e-6 || Math.Abs(high.DoubleValue() - 1) > 1e-6)
                return false;
        }

        return true;
    }

    public static PdfStream? GetSoftMask(PdfStream stream)
    {
        PdfObject? value = stream.Get(PdfName.SMask);
        if (value == null || value.IsNull())
            return null;
        if (value is PdfName name && PdfName.None.Equals(name))
            return null;
        return value as PdfStream;
    }

    public static PdfStream? GetStencilMask(PdfStream stream)
    {
        PdfObject? value = stream.Get(PdfName.Mask);
        return value as PdfStream;
    }

    public static double[]? GetColorKeyMask(PdfStream stream)
    {
        if (stream.Get(PdfName.Mask) is not PdfArray array || array.Size() < 2)
            return null;

        var values = new double[array.Size()];
        for (int i = 0; i < array.Size(); i++)
        {
            PdfNumber? number = array.GetAsNumber(i);
            if (number == null)
                return null;
            values[i] = number.DoubleValue();
        }

        return values;
    }

    public static bool HasAlphaMask(PdfStream stream)
    {
        PdfObject? mask = stream.Get(PdfName.Mask);
        bool hasMask = mask != null && !mask.IsNull() && !(mask is PdfName name && PdfName.None.Equals(name));
        return GetSoftMask(stream) != null || hasMask;
    }

    public static bool TryDecodeRaw(PdfStream stream, PdfResources? resources, out DecodedPixels pixels)
    {
        pixels = null!;
        int width = stream.GetAsInt(PdfName.Width) ?? 0;
        int height = stream.GetAsInt(PdfName.Height) ?? 0;
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
            return false;

        int bpc = stream.GetAsInt(PdfName.BitsPerComponent) ?? 8;
        if (!TryParseColorSpace(stream.Get(PdfName.ColorSpace), resources, 0, out ImageColorSpace? colorSpace))
            return false;

        if (!TryReadRawSamples(stream, width, height, colorSpace.Components, bpc, out byte[] samples))
            return false;

        (double Min, double Max)[] ranges = GetDecodeRanges(stream, colorSpace.Components);
        if (colorSpace.Kind == ImageColorKind.Indexed && stream.GetAsArray(PdfName.Decode) == null)
        {
            // For Indexed images the default Decode range is [0 hival] in index units.
            ranges[0] = (0d, colorSpace.Hival);
        }

        byte[]? softMaskLevels = null;
        int softMaskWidth = 0, softMaskHeight = 0;
        PdfStream? softMask = GetSoftMask(stream);
        if (softMask != null && !TryDecodeGrayLevels(softMask, resources, out softMaskWidth, out softMaskHeight, out softMaskLevels))
            return false;

        byte[]? stencilLevels = null;
        int stencilWidth = 0, stencilHeight = 0;
        PdfStream? stencil = GetStencilMask(stream);
        if (stencil != null && !TryDecodeGrayLevels(stencil, resources, out stencilWidth, out stencilHeight, out stencilLevels))
            return false;

        double[]? colorKey = GetColorKeyMask(stream);
        int maxValue = (1 << bpc) - 1;
        long rowBytes = ((long)width * colorSpace.Components * bpc + 7) / 8;
        var rgba = new byte[width * height * 4];
        var rawValues = new int[colorSpace.Components];
        var decoded = new double[colorSpace.Components];

        for (int y = 0; y < height; y++)
        {
            long rowStart = rowBytes * y;
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < colorSpace.Components; c++)
                    rawValues[c] = ReadRawSample(samples, rowStart, x, colorSpace.Components, bpc, c);

                for (int c = 0; c < colorSpace.Components; c++)
                {
                    double normalized = maxValue > 0 ? rawValues[c] / (double)maxValue : 0;
                    double value = ranges[c].Min + normalized * (ranges[c].Max - ranges[c].Min);
                    decoded[c] = Math.Clamp(value, 0, 1);
                }

                byte r, g, b;
                if (colorSpace.Kind == ImageColorKind.Indexed)
                {
                    int hival = colorSpace.Hival;
                    double rawNormalized = maxValue > 0 ? rawValues[0] / (double)maxValue : 0;
                    double indexValue = ranges[0].Min + rawNormalized * (ranges[0].Max - ranges[0].Min);
                    int index = Math.Clamp((int)Math.Round(indexValue, MidpointRounding.AwayFromZero), 0, hival);
                    byte[] palette = colorSpace.PaletteRgb!;
                    r = palette[index * 3];
                    g = palette[index * 3 + 1];
                    b = palette[index * 3 + 2];
                }
                else if (colorSpace.Kind == ImageColorKind.Gray)
                {
                    r = g = b = (byte)Math.Round(decoded[0] * 255);
                }
                else if (colorSpace.Kind == ImageColorKind.Rgb)
                {
                    r = (byte)Math.Round(decoded[0] * 255);
                    g = (byte)Math.Round(decoded[1] * 255);
                    b = (byte)Math.Round(decoded[2] * 255);
                }
                else
                {
                    double c = decoded[0], m = decoded[1], yellow = decoded[2], k = decoded[3];
                    r = (byte)Math.Round(255 * Math.Clamp((1 - c) * (1 - k), 0, 1));
                    g = (byte)Math.Round(255 * Math.Clamp((1 - m) * (1 - k), 0, 1));
                    b = (byte)Math.Round(255 * Math.Clamp((1 - yellow) * (1 - k), 0, 1));
                }

                int alpha = 255;
                if (colorKey != null)
                {
                    bool masked = true;
                    for (int c = 0; c < colorSpace.Components && 2 * c + 1 < colorKey.Length; c++)
                    {
                        if (rawValues[c] < colorKey[2 * c] || rawValues[c] > colorKey[2 * c + 1])
                        {
                            masked = false;
                            break;
                        }
                    }

                    if (masked)
                        alpha = 0;
                }

                if (alpha > 0 && stencilLevels != null)
                {
                    int level = stencilLevels[MapCoordinate(y, height, stencilHeight) * stencilWidth + MapCoordinate(x, width, stencilWidth)];
                    alpha = alpha * (255 - level) / 255;
                }

                if (alpha > 0 && softMaskLevels != null)
                {
                    int level = softMaskLevels[MapCoordinate(y, height, softMaskHeight) * softMaskWidth + MapCoordinate(x, width, softMaskWidth)];
                    alpha = alpha * level / 255;
                }

                int offset = (y * width + x) * 4;
                rgba[offset] = r;
                rgba[offset + 1] = g;
                rgba[offset + 2] = b;
                rgba[offset + 3] = (byte)alpha;
            }
        }

        pixels = new DecodedPixels { Width = width, Height = height, Rgba = rgba };
        return true;
    }

    public static bool TryDecodeWithImageSharp(PdfStream stream, PdfResources? resources, out DecodedPixels pixels)
    {
        pixels = null!;

        byte[] bytes;
        try
        {
            bytes = new PdfImageXObject(stream).GetImageBytes();
        }
        catch
        {
            return false;
        }

        if (bytes == null || bytes.Length == 0)
            return false;

        try
        {
            using Image<Rgba32> image = Image.Load<Rgba32>(bytes);
            int width = image.Width;
            int height = image.Height;
            if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
                return false;

            var rgba = new byte[width * height * 4];
            image.CopyPixelDataTo(MemoryMarshal.Cast<byte, Rgba32>(rgba.AsSpan()));

            if (!IsIdentityDecode(stream))
            {
                ImageColorSpace colorSpace = TryParseColorSpace(stream.Get(PdfName.ColorSpace), resources, 0, out ImageColorSpace? parsed)
                    ? parsed
                    : new ImageColorSpace { Kind = ImageColorKind.Rgb, Components = 3 };
                (double Min, double Max)[] ranges = GetDecodeRanges(stream, colorSpace.Kind == ImageColorKind.Gray ? 1 : 3);
                ApplyDecodeToRgba(rgba, width, height, colorSpace.Kind, ranges);
            }

            if (!ApplyMasksToRgba(stream, resources, width, height, rgba))
                return false;

            pixels = new DecodedPixels { Width = width, Height = height, Rgba = rgba };
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryDecodeGrayLevels(PdfStream maskStream, PdfResources? resources, out int width, out int height, out byte[] levels)
    {
        width = 0;
        height = 0;
        levels = [];

        int w = maskStream.GetAsInt(PdfName.Width) ?? 0;
        int h = maskStream.GetAsInt(PdfName.Height) ?? 0;
        if (w <= 0 || h <= 0 || (long)w * h > MaxPixels)
            return false;

        int bpc = maskStream.GetAsInt(PdfName.BitsPerComponent) ?? 8;
        bool isImageMask = maskStream.GetAsBool(PdfName.ImageMask) == true;
        if (!isImageMask)
        {
            if (!TryParseColorSpace(maskStream.Get(PdfName.ColorSpace), resources, 0, out ImageColorSpace? cs) || cs.Components != 1)
                return TryDecodeGrayLevelsWithImageSharp(maskStream, out width, out height, out levels);
        }

        if (!TryReadRawSamples(maskStream, w, h, 1, bpc, out byte[] samples))
            return TryDecodeGrayLevelsWithImageSharp(maskStream, out width, out height, out levels);

        (double Min, double Max)[] ranges = GetDecodeRanges(maskStream, 1);
        int maxValue = (1 << bpc) - 1;
        long rowBytes = ((long)w * bpc + 7) / 8;
        var result = new byte[w * h];

        for (int y = 0; y < h; y++)
        {
            long rowStart = rowBytes * y;
            for (int x = 0; x < w; x++)
            {
                int raw = ReadRawSample(samples, rowStart, x, 1, bpc, 0);
                double normalized = maxValue > 0 ? raw / (double)maxValue : 0;
                double value = Math.Clamp(ranges[0].Min + normalized * (ranges[0].Max - ranges[0].Min), 0, 1);
                result[y * w + x] = (byte)Math.Round(value * 255);
            }
        }

        width = w;
        height = h;
        levels = result;
        return true;
    }

    private static bool TryDecodeGrayLevelsWithImageSharp(PdfStream maskStream, out int width, out int height, out byte[] levels)
    {
        width = 0;
        height = 0;
        levels = [];

        try
        {
            byte[] bytes = new PdfImageXObject(maskStream).GetImageBytes();
            using Image<Rgba32> image = Image.Load<Rgba32>(bytes);
            width = image.Width;
            height = image.Height;
            var result = new byte[width * height];
            (double Min, double Max)[] ranges = GetDecodeRanges(maskStream, 1);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    double normalized = image[x, y].R / 255.0;
                    double value = Math.Clamp(ranges[0].Min + normalized * (ranges[0].Max - ranges[0].Min), 0, 1);
                    result[y * width + x] = (byte)Math.Round(value * 255);
                }
            }

            levels = result;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyDecodeToRgba(byte[] rgba, int width, int height, ImageColorKind kind, (double Min, double Max)[] ranges)
    {
        (double Min, double Max) rRange = RangeFor(ranges, 0);
        (double Min, double Max) gRange = kind == ImageColorKind.Gray ? rRange : RangeFor(ranges, 1);
        (double Min, double Max) bRange = kind == ImageColorKind.Gray ? rRange : RangeFor(ranges, 2);

        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = MapChannel(rgba[i], rRange);
            rgba[i + 1] = MapChannel(rgba[i + 1], gRange);
            rgba[i + 2] = MapChannel(rgba[i + 2], bRange);
        }
    }

    private static (double Min, double Max) RangeFor((double Min, double Max)[] ranges, int index)
        => index < ranges.Length ? ranges[index] : (0d, 1d);

    private static byte MapChannel(byte value, (double Min, double Max) range)
    {
        double normalized = value / 255.0;
        double mapped = Math.Clamp(range.Min + normalized * (range.Max - range.Min), 0, 1);
        return (byte)Math.Round(mapped * 255, MidpointRounding.AwayFromZero);
    }

    private static bool ApplyMasksToRgba(PdfStream stream, PdfResources? resources, int width, int height, byte[] rgba)
    {
        PdfStream? softMask = GetSoftMask(stream);
        if (softMask != null)
        {
            if (!TryDecodeGrayLevels(softMask, resources, out int sw, out int sh, out byte[] levels))
                return false;
            ApplyLevels(levels, sw, sh, width, height, rgba, invert: false);
        }

        PdfStream? stencil = GetStencilMask(stream);
        if (stencil != null)
        {
            if (!TryDecodeGrayLevels(stencil, resources, out int sw, out int sh, out byte[] levels))
                return false;
            ApplyLevels(levels, sw, sh, width, height, rgba, invert: true);
        }

        double[]? colorKey = GetColorKeyMask(stream);
        if (colorKey != null)
        {
            int bpc = stream.GetAsInt(PdfName.BitsPerComponent) ?? 8;
            int maxValue = (1 << bpc) - 1;
            byte[] samples = [];
            bool haveRaw = TryParseColorSpace(stream.Get(PdfName.ColorSpace), resources, 0, out ImageColorSpace? cs)
                && TryReadRawSamples(stream, width, height, cs.Components, bpc, out samples);
            long rowBytes = ((long)width * (cs?.Components ?? 3) * bpc + 7) / 8;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int offset = (y * width + x) * 4;
                    bool masked = true;
                    int components = cs?.Components ?? 3;
                    for (int c = 0; c < components && 2 * c + 1 < colorKey.Length; c++)
                    {
                        double value = haveRaw
                            ? ReadRawSample(samples, rowBytes * y, x, components, bpc, c)
                            : rgba[offset + c] * (double)maxValue / 255.0;
                        if (value < colorKey[2 * c] || value > colorKey[2 * c + 1])
                        {
                            masked = false;
                            break;
                        }
                    }

                    if (masked)
                        rgba[offset + 3] = 0;
                }
            }
        }

        return true;
    }

    private static void ApplyLevels(byte[] levels, int sourceWidth, int sourceHeight, int width, int height, byte[] rgba, bool invert)
    {
        for (int y = 0; y < height; y++)
        {
            int sy = MapCoordinate(y, height, sourceHeight);
            for (int x = 0; x < width; x++)
            {
                int sx = MapCoordinate(x, width, sourceWidth);
                int level = levels[sy * sourceWidth + sx];
                int factor = invert ? 255 - level : level;
                int offset = (y * width + x) * 4;
                rgba[offset + 3] = (byte)(rgba[offset + 3] * factor / 255);
            }
        }
    }

    private static int MapCoordinate(int coordinate, int targetSize, int sourceSize)
        => sourceSize == targetSize ? coordinate : (int)((long)coordinate * sourceSize / targetSize);

    private static (double Min, double Max)[] GetDecodeRanges(PdfStream stream, int components)
    {
        components = Math.Max(1, components);
        var ranges = new (double Min, double Max)[components];
        Array.Fill(ranges, (0d, 1d));

        PdfArray? decode = stream.GetAsArray(PdfName.Decode);
        if (decode == null)
            return ranges;

        for (int i = 0; i < components && 2 * i + 1 < decode.Size(); i++)
        {
            PdfNumber? low = decode.GetAsNumber(2 * i);
            PdfNumber? high = decode.GetAsNumber(2 * i + 1);
            if (low != null && high != null)
                ranges[i] = (low.DoubleValue(), high.DoubleValue());
        }

        return ranges;
    }

    private static bool HasOnlyRawFilters(PdfStream stream)
    {
        PdfObject? filter = stream.Get(PdfName.Filter);
        if (filter == null || filter.IsNull())
            return true;

        var names = new List<PdfName>();
        if (filter is PdfName single)
        {
            names.Add(single);
        }
        else if (filter is PdfArray array)
        {
            for (int i = 0; i < array.Size(); i++)
            {
                PdfName? name = array.GetAsName(i);
                if (name == null)
                    return false;
                names.Add(name);
            }
        }
        else
        {
            return false;
        }

        foreach (PdfName name in names)
        {
            bool raw = PdfName.FlateDecode.Equals(name)
                || PdfName.LZWDecode.Equals(name)
                || PdfName.ASCII85Decode.Equals(name)
                || PdfName.ASCIIHexDecode.Equals(name)
                || PdfName.RunLengthDecode.Equals(name);
            if (!raw)
                return false;
        }

        return true;
    }

    private static bool TryReadRawSamples(PdfStream stream, int width, int height, int components, int bpc, out byte[] samples)
    {
        samples = [];
        if (width <= 0 || height <= 0 || components <= 0)
            return false;
        if (bpc != 1 && bpc != 2 && bpc != 4 && bpc != 8 && bpc != 16)
            return false;
        if (!HasOnlyRawFilters(stream))
            return false;

        byte[] bytes;
        try
        {
            bytes = stream.GetBytes();
        }
        catch
        {
            return false;
        }

        if (bytes == null)
            return false;

        long rowBytes = ((long)width * components * bpc + 7) / 8;
        long expected = rowBytes * height;
        if (bytes.LongLength < expected)
            return false;

        samples = bytes;
        return true;
    }

    private static int ReadRawSample(byte[] data, long rowStart, int pixelIndex, int components, int bpc, int component)
    {
        long sampleIndex = (long)pixelIndex * components + component;
        long bitOffset = sampleIndex * bpc;
        long byteIndex = rowStart + (bitOffset >> 3);
        if (bpc == 16)
            return (data[byteIndex] << 8) | data[byteIndex + 1];

        int shift = 8 - bpc - (int)(bitOffset & 7);
        int mask = (1 << bpc) - 1;
        return (data[byteIndex] >> shift) & mask;
    }

    private static bool TryParseColorSpace(PdfObject? colorSpace, PdfResources? resources, int depth, out ImageColorSpace result)
    {
        result = null!;
        if (colorSpace == null || depth > 8)
            return false;

        if (colorSpace is PdfName name)
        {
            if (PdfName.DeviceGray.Equals(name))
            {
                result = new ImageColorSpace { Kind = ImageColorKind.Gray, Components = 1 };
                return true;
            }

            if (PdfName.DeviceRGB.Equals(name))
            {
                result = new ImageColorSpace { Kind = ImageColorKind.Rgb, Components = 3 };
                return true;
            }

            if (PdfName.DeviceCMYK.Equals(name))
            {
                result = new ImageColorSpace { Kind = ImageColorKind.Cmyk, Components = 4 };
                return true;
            }

            if (resources != null)
            {
                PdfDictionary? named = resources.GetResource(PdfName.ColorSpace);
                PdfObject? mapped = named?.Get(name);
                if (mapped != null && !mapped.IsNull() && !ReferenceEquals(mapped, colorSpace))
                    return TryParseColorSpace(mapped, resources, depth + 1, out result);
            }

            return false;
        }

        if (colorSpace is not PdfArray array || array.Size() < 1)
            return false;

        PdfName? family = array.GetAsName(0);
        if (PdfName.Indexed.Equals(family))
        {
            if (array.Size() < 4)
                return false;
            if (!TryParseColorSpace(array.Get(1), resources, depth + 1, out ImageColorSpace baseCs) || baseCs.Kind == ImageColorKind.Indexed)
                return false;

            PdfNumber? hivalNumber = array.GetAsNumber(2);
            if (hivalNumber == null)
                return false;
            int hival = hivalNumber.IntValue();
            if (hival < 0 || hival > 65535)
                return false;

            byte[]? lookup = null;
            PdfObject? lookupObject = array.Get(3);
            if (lookupObject is PdfStream lookupStream)
            {
                try { lookup = lookupStream.GetBytes(); } catch { return false; }
            }
            else if (lookupObject is PdfString lookupString)
            {
                lookup = lookupString.GetValueBytes();
            }

            if (lookup == null || lookup.Length < (hival + 1) * baseCs.Components)
                return false;

            var palette = new byte[(hival + 1) * 3];
            for (int i = 0; i <= hival; i++)
            {
                byte r, g, b;
                if (baseCs.Kind == ImageColorKind.Gray)
                {
                    r = g = b = lookup[i];
                }
                else if (baseCs.Kind == ImageColorKind.Rgb)
                {
                    r = lookup[i * 3];
                    g = lookup[i * 3 + 1];
                    b = lookup[i * 3 + 2];
                }
                else
                {
                    double c = lookup[i * 4] / 255.0;
                    double m = lookup[i * 4 + 1] / 255.0;
                    double yellow = lookup[i * 4 + 2] / 255.0;
                    double k = lookup[i * 4 + 3] / 255.0;
                    r = (byte)Math.Round(255 * Math.Clamp((1 - c) * (1 - k), 0, 1));
                    g = (byte)Math.Round(255 * Math.Clamp((1 - m) * (1 - k), 0, 1));
                    b = (byte)Math.Round(255 * Math.Clamp((1 - yellow) * (1 - k), 0, 1));
                }

                palette[i * 3] = r;
                palette[i * 3 + 1] = g;
                palette[i * 3 + 2] = b;
            }

            result = new ImageColorSpace
            {
                Kind = ImageColorKind.Indexed,
                Components = 1,
                Hival = hival,
                PaletteRgb = palette
            };
            return true;
        }

        if (PdfName.ICCBased.Equals(family))
        {
            if (array.Size() < 2 || array.Get(1) is not PdfStream profile)
                return false;
            int n = profile.GetAsInt(PdfName.N) ?? 0;
            result = n switch
            {
                1 => new ImageColorSpace { Kind = ImageColorKind.Gray, Components = 1 },
                3 => new ImageColorSpace { Kind = ImageColorKind.Rgb, Components = 3 },
                4 => new ImageColorSpace { Kind = ImageColorKind.Cmyk, Components = 4 },
                _ => null!
            };
            return result != null;
        }

        if (PdfName.CalGray.Equals(family))
        {
            result = new ImageColorSpace { Kind = ImageColorKind.Gray, Components = 1 };
            return true;
        }

        if (PdfName.CalRGB.Equals(family))
        {
            result = new ImageColorSpace { Kind = ImageColorKind.Rgb, Components = 3 };
            return true;
        }

        return false;
    }
}
