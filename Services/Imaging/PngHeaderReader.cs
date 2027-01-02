using System.Buffers.Binary;
using System.Text;

using RanaPdfTool.Models;

using SixLabors.ImageSharp;

namespace RanaPdfTool.Services.Imaging;

/// <summary>Reads PNG dimensions, eXIf orientation, pHYs resolution and alpha hints without decoding pixels.</summary>
internal static class PngHeaderReader
{
    private const double FALLBACK_DPI = 72d;
    private const int MAX_EXIF_CHUNK_LENGTH = 1024 * 1024;
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static ImageMetadata Read(Stream stream)
    {
        Span<byte> signature = stackalloc byte[8];
        if (HeaderIo.ReadFully(stream, signature) < 8 || !signature.SequenceEqual(Signature))
            throw new InvalidImageContentException("The file is not a valid PNG image.");

        int width = 0;
        int height = 0;
        bool hasIhdr = false;
        bool hasAlpha = false;
        bool hasPhys = false;
        double? physDpi = null;
        bool hasExif = false;
        int orientation = 1;

        Span<byte> header = stackalloc byte[8];
        Span<byte> ihdr = stackalloc byte[13];
        Span<byte> phys = stackalloc byte[9];

        while (true)
        {
            if (HeaderIo.ReadFully(stream, header) < 8)
                break;
            long length = ((long)header[0] << 24) | ((long)header[1] << 16) | ((long)header[2] << 8) | header[3];
            if (length is < 0 or > int.MaxValue)
                throw new InvalidImageContentException("The PNG image contains an invalid chunk length.");

            string type = Encoding.ASCII.GetString(header[4..8]);
            switch (type)
            {
                case "IHDR":
                    if (length < 13 || HeaderIo.ReadFully(stream, ihdr) < 13)
                        throw new InvalidImageContentException("The PNG image contains an invalid IHDR chunk.");
                    uint w = BinaryPrimitives.ReadUInt32BigEndian(ihdr[..4]);
                    uint h = BinaryPrimitives.ReadUInt32BigEndian(ihdr.Slice(4, 4));
                    if (w == 0 || h == 0 || w > int.MaxValue || h > int.MaxValue)
                        throw new InvalidImageContentException("The PNG image does not contain valid dimensions.");
                    width = (int)w;
                    height = (int)h;
                    int colorType = ihdr[9];
                    if (colorType is 4 or 6)
                        hasAlpha = true;
                    hasIhdr = true;
                    HeaderIo.Skip(stream, length - 13 + 4);
                    break;
                case "pHYs":
                    if (!hasPhys && length == 9 && HeaderIo.ReadFully(stream, phys) == 9)
                    {
                        uint pixelsPerMetreX = BinaryPrimitives.ReadUInt32BigEndian(phys[..4]);
                        int unit = phys[8];
                        hasPhys = true;
                        if (unit == 1 && pixelsPerMetreX > 0)
                        {
                            double pixelsPerInch = pixelsPerMetreX * 0.0254d;
                            if (double.IsFinite(pixelsPerInch) && pixelsPerInch > 0)
                                physDpi = pixelsPerInch;
                        }

                        HeaderIo.Skip(stream, 4);
                    }
                    else
                    {
                        HeaderIo.Skip(stream, length + 4);
                    }

                    break;
                case "tRNS":
                    hasAlpha = true;
                    HeaderIo.Skip(stream, length + 4);
                    break;
                case "eXIf":
                    if (!hasExif && length > 0 && length <= MAX_EXIF_CHUNK_LENGTH)
                    {
                        byte[] data = new byte[length];
                        if (HeaderIo.ReadFully(stream, data) < length)
                            throw new InvalidImageContentException("The PNG eXIf chunk is truncated.");
                        var info = ExifReader.Parse(data);
                        if (info.HasValue)
                        {
                            hasExif = true;
                            orientation = info.Value.Orientation;
                        }

                        HeaderIo.Skip(stream, 4);
                    }
                    else
                    {
                        HeaderIo.Skip(stream, length + 4);
                    }

                    break;
                default:
                    HeaderIo.Skip(stream, length + 4);
                    break;
            }

            if (type == "IEND")
                break;
        }

        if (!hasIhdr)
            throw new InvalidImageContentException("The PNG image does not contain an IHDR chunk.");

        double dpi = physDpi ?? FALLBACK_DPI;
        return new ImageMetadata(width, height, orientation, dpi, "png", hasAlpha);
    }
}
