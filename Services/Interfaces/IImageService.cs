using RanaPdfTool.Models;

namespace RanaPdfTool.Services.Interfaces;

public interface IImageService
{
    /// <summary>Reads orientation, DPI, dimensions and alpha hints without decoding the full image into memory.</summary>
    ImageMetadata InspectImage(string imagePath);

    /// <summary>Decodes a PNG, applies EXIF orientation, composites transparency onto white, and writes JPEG.</summary>
    void ConvertPngToJpeg(string imagePath, Stream outputStream, int quality);

    /// <summary>Re-encodes an in-memory image as JPEG.</summary>
    void SaveBytesAsJpeg(byte[] imageBytes, Stream outputStream, int quality);

    /// <summary>Returns an extension without dot, or null when the format cannot be detected.</summary>
    string? DetectFormatExtension(byte[] imageBytes);
}
