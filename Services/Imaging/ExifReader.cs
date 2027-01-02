namespace RanaPdfTool.Services.Imaging;

/// <summary>EXIF facts from IFD0 that the image pipeline needs.</summary>
internal readonly record struct ExifInfo(int Orientation, double? Dpi);

/// <summary>Minimal, bounds-checked TIFF/EXIF IFD0 reader (orientation and X resolution).</summary>
internal static class ExifReader
{
    private const int ORIENTATION_TAG = 0x0112;
    private const int X_RESOLUTION_TAG = 0x011A;
    private const int RESOLUTION_UNIT_TAG = 0x0128;

    public static ExifInfo? Parse(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
            return null;

        bool littleEndian;
        if (tiff[0] == (byte)'I' && tiff[1] == (byte)'I')
            littleEndian = true;
        else if (tiff[0] == (byte)'M' && tiff[1] == (byte)'M')
            littleEndian = false;
        else
            return null;

        if (ReadUInt16(tiff, 2, littleEndian) != 42)
            return null;
        long ifdOffset = ReadUInt32(tiff, 4, littleEndian);
        if (ifdOffset < 8 || ifdOffset + 2 > tiff.Length)
            return null;

        int entryCount = ReadUInt16(tiff, (int)ifdOffset, littleEndian);
        int entriesStart = (int)ifdOffset + 2;
        int availableEntries = (tiff.Length - entriesStart) / 12;
        if (entryCount > availableEntries)
            entryCount = availableEntries;

        int? rawOrientation = null;
        double? xResolution = null;
        int? resolutionUnit = null;

        for (int i = 0; i < entryCount; i++)
        {
            int entry = entriesStart + (i * 12);
            int tag = ReadUInt16(tiff, entry, littleEndian);
            int type = ReadUInt16(tiff, entry + 2, littleEndian);
            long count = ReadUInt32(tiff, entry + 4, littleEndian);

            switch (tag)
            {
                case ORIENTATION_TAG when rawOrientation is null:
                    if (type == 3 && count >= 1)
                    {
                        int value = ReadUInt16(tiff, entry + 8, littleEndian);
                        rawOrientation = value is >= 1 and <= 8 ? value : 0;
                    }
                    break;
                case X_RESOLUTION_TAG when xResolution is null:
                    if (type == 5 && count >= 1)
                    {
                        long valueOffset = ReadUInt32(tiff, entry + 8, littleEndian);
                        if (valueOffset + 8 <= tiff.Length)
                        {
                            uint numerator = ReadUInt32(tiff, (int)valueOffset, littleEndian);
                            uint denominator = ReadUInt32(tiff, (int)valueOffset + 4, littleEndian);
                            if (denominator != 0 && numerator != 0)
                            {
                                double value = (double)numerator / denominator;
                                if (double.IsFinite(value) && value > 0)
                                    xResolution = value;
                            }
                        }
                    }
                    break;
                case RESOLUTION_UNIT_TAG when resolutionUnit is null:
                    if (type == 3 && count >= 1)
                        resolutionUnit = ReadUInt16(tiff, entry + 8, littleEndian);
                    break;
            }
        }

        int orientation = rawOrientation is >= 1 and <= 8 ? rawOrientation.Value : 1;
        double? dpi = null;
        if (xResolution is > 0)
        {
            int unit = resolutionUnit ?? 2; // EXIF default is inches
            if (unit == 2)
                dpi = xResolution;
            else if (unit == 3)
                dpi = xResolution * 2.54d;
        }

        return new ExifInfo(orientation, dpi);
    }

    private static int ReadUInt16(ReadOnlySpan<byte> data, int offset, bool littleEndian) => offset < 0 || offset + 2 > data.Length
            ? 0
            : littleEndian
            ? data[offset] | (data[offset + 1] << 8)
            : (data[offset] << 8) | data[offset + 1];

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset, bool littleEndian) => offset < 0 || offset + 4 > data.Length
            ? 0
            : littleEndian
            ? (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24))
            : (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
}
