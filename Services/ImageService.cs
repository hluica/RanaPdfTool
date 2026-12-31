using RanaPdfTool.Models;
using RanaPdfTool.Services.Imaging;
using RanaPdfTool.Services.Interfaces;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace RanaPdfTool.Services;

public class ImageService : IImageService
{
    public ImageMetadata InspectImage(string imagePath) => ImageHeaderReader.Read(imagePath);

    public void ConvertPngToJpeg(string imagePath, Stream outputStream, int quality)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(outputStream);
        ValidateQuality(quality);

        using Image<Rgba32> image = Image.Load<Rgba32>(imagePath);
        image.Mutate(context => context.AutoOrient());
        AlphaCompositor.CompositeOnWhite(image);
        ClearOrientation(image);
        SaveJpeg(image, outputStream, quality);
    }

    public void SaveBytesAsJpeg(byte[] imageBytes, Stream outputStream, int quality)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        ArgumentNullException.ThrowIfNull(outputStream);
        ValidateQuality(quality);

        using Image<Rgba32> image = Image.Load<Rgba32>(imageBytes);
        AlphaCompositor.CompositeOnWhite(image);
        ClearOrientation(image);
        SaveJpeg(image, outputStream, quality);
    }

    public string? DetectFormatExtension(byte[] imageBytes)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        if (imageBytes.Length == 0) return null;

        try
        {
            IImageFormat format = Image.DetectFormat(imageBytes);
            return ImageHeaderReader.GetExtension(format);
        }
        catch (Exception exception) when (exception is UnknownImageFormatException or InvalidImageContentException or ArgumentException)
        {
            return null;
        }
    }

    private static void SaveJpeg(Image<Rgba32> image, Stream outputStream, int quality)
    {
        image.Save(outputStream, new JpegEncoder { Quality = quality });
    }

    private static void ClearOrientation(Image<Rgba32> image)
    {
        // The pixels written here are already in display orientation (or intentionally untouched for
        // extract); strip EXIF orientation so viewers do not rotate the output a second time.
        image.Metadata.ExifProfile?.RemoveValue(ExifTag.Orientation);
    }

    private static void ValidateQuality(int quality)
    {
        if (quality is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(quality), quality, "JPEG quality must be between 1 and 100.");
    }
}
