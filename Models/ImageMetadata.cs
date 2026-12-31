namespace RanaPdfTool.Models;

/// <summary>Metadata read from an image header without decoding its pixels.</summary>
public sealed record ImageMetadata(
    int PixelWidth,
    int PixelHeight,
    int Orientation,
    double Dpi,
    string Extension,
    bool HasAlphaMask,
    string? Warning = null)
{
    public int DisplayWidth => Orientation is >= 5 and <= 8 ? PixelHeight : PixelWidth;
    public int DisplayHeight => Orientation is >= 5 and <= 8 ? PixelWidth : PixelHeight;
    public long BilledBytes => checked((long)PixelWidth * PixelHeight * 4L);
}
