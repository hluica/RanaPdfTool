using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Services.Imaging;

/// <summary>Composites straight-alpha pixels onto a white background before JPEG encoding.</summary>
internal static class AlphaCompositor
{
    private const byte OPAQUE = 255;

    /// <summary>
    /// Applies the straight-alpha compositing formula from UPDATE_GUIDE 3.6/3.9:
    /// out = round(alpha * color + (1 - alpha) * 255), with alpha normalised to 0..1.
    /// </summary>
    public static byte BlendChannel(byte color, byte alpha)
    {
        if (alpha == OPAQUE)
            return color;
        if (alpha == 0)
            return OPAQUE;

        // (alpha * color + (255 - alpha) * 255) / 255, rounded half up.
        // Because 255 is odd and the numerator is an integer, an exact .5 case cannot occur.
        int value = (alpha * color) + ((OPAQUE - alpha) * OPAQUE);
        return (byte)((value + 127) / 255);
    }

    public static void CompositeOnWhite(Image<Rgba32> image)
    {
        ArgumentNullException.ThrowIfNull(image);
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    var pixel = row[x];
                    if (pixel.A == OPAQUE)
                        continue;
                    row[x] = new Rgba32(
                        BlendChannel(pixel.R, pixel.A),
                        BlendChannel(pixel.G, pixel.A),
                        BlendChannel(pixel.B, pixel.A),
                        OPAQUE);
                }
            }
        });
    }
}
