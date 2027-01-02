using RanaPdfTool.Models;

using SixLabors.ImageSharp;

namespace RanaPdfTool.Services.Imaging;

/// <summary>Reads JPEG dimensions, EXIF orientation and resolution from markers without decoding pixels.</summary>
internal static class JpegHeaderReader
{
    private const double FALLBACK_DPI = 72d;

    public static ImageMetadata Read(Stream stream)
    {
        Span<byte> soi = stackalloc byte[2];
        if (HeaderIo.ReadFully(stream, soi) < 2 || soi[0] != 0xFF || soi[1] != 0xD8)
            throw new InvalidImageContentException("The file is not a valid JPEG image.");

        int width = 0;
        int height = 0;
        bool hasJfif = false;
        int jfifUnits = 0;
        int jfifXDensity = 0;
        bool hasExif = false;
        int orientation = 1;
        double? exifDpi = null;
        Span<byte> lengthBytes = stackalloc byte[2];
        Span<byte> app0 = stackalloc byte[14];
        Span<byte> sof = stackalloc byte[5];

        while (true)
        {
            int prefix = stream.ReadByte();
            if (prefix < 0)
                break;
            if (prefix != 0xFF)
                throw new InvalidImageContentException("The JPEG image contains an invalid marker.");

            int marker = stream.ReadByte();
            while (marker == 0xFF)
                marker = stream.ReadByte();
            if (marker < 0)
                break;
            if (marker == 0xD8)
                continue;
            if (marker is 0xD9 or 0xDA)
                break;
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
                continue;

            if (HeaderIo.ReadFully(stream, lengthBytes) < 2)
                break;
            int segmentLength = (lengthBytes[0] << 8) | lengthBytes[1];
            if (segmentLength < 2)
                throw new InvalidImageContentException("The JPEG image contains an invalid segment length.");
            int payloadLength = segmentLength - 2;

            if (marker == 0xE0)
            {
                int toRead = Math.Min(payloadLength, 14);
                if (HeaderIo.ReadFully(stream, app0[..toRead]) < toRead)
                    break;
                HeaderIo.Skip(stream, payloadLength - toRead);
                if (!hasJfif && toRead >= 14 && IsJfif(app0))
                {
                    hasJfif = true;
                    jfifUnits = app0[7];
                    jfifXDensity = (app0[8] << 8) | app0[9];
                }

                continue;
            }

            if (marker == 0xE1)
            {
                if (payloadLength < 14)
                {
                    HeaderIo.Skip(stream, payloadLength);
                    continue;
                }

                byte[] payload = new byte[payloadLength];
                if (HeaderIo.ReadFully(stream, payload) < payloadLength)
                    break;
                if (!hasExif && IsExif(payload))
                {
                    var info = ExifReader.Parse(payload.AsSpan(6, payloadLength - 6));
                    if (info.HasValue)
                    {
                        hasExif = true;
                        orientation = info.Value.Orientation;
                        exifDpi = info.Value.Dpi;
                    }
                }

                continue;
            }

            if (IsStartOfFrame(marker))
            {
                if (payloadLength < 5 || HeaderIo.ReadFully(stream, sof) < 5)
                    break;
                height = (sof[1] << 8) | sof[2];
                width = (sof[3] << 8) | sof[4];
                HeaderIo.Skip(stream, payloadLength - 5);
                continue;
            }

            HeaderIo.Skip(stream, payloadLength);
        }

        if (width <= 0 || height <= 0)
            throw new InvalidImageContentException("The JPEG image does not contain valid dimensions.");

        double dpi = ResolveDpi(hasJfif, jfifUnits, jfifXDensity, exifDpi);
        return new ImageMetadata(width, height, orientation, dpi, "jpg", false);
    }

    private static double ResolveDpi(bool hasJfif, int units, int xDensity, double? exifDpi)
    {
        if (hasJfif && xDensity > 0)
        {
            double? jfifDpi = units switch
            {
                1 => xDensity, // dots per inch
                2 => xDensity * 2.54d, // dots per centimetre
                _ => null, // unit 0 is only an aspect ratio
            };
            if (jfifDpi is { } value && value > 0 && double.IsFinite(value))
                return value;
        }

        return exifDpi is { } fromExif && fromExif > 0 && double.IsFinite(fromExif) ? fromExif : FALLBACK_DPI;
    }

    private static bool IsJfif(ReadOnlySpan<byte> app0) =>
        app0[0] == (byte)'J' && app0[1] == (byte)'F' && app0[2] == (byte)'I' && app0[3] == (byte)'F' && app0[4] == 0;

    private static bool IsExif(ReadOnlySpan<byte> payload) =>
        payload[0] == (byte)'E' && payload[1] == (byte)'x' && payload[2] == (byte)'i' && payload[3] == (byte)'f' && payload[4] == 0 && payload[5] == 0;

    private static bool IsStartOfFrame(int marker) =>
        marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC;
}
