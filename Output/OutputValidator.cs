using iText.Kernel.Pdf;

using RanaPdfTool.Errors;

using SixLabors.ImageSharp;

namespace RanaPdfTool.Output;

public static class OutputValidator
{
    public static void ValidatePdf(string path)
    {
        try
        {
            using var reader = new PdfReader(path);
            using var document = new PdfDocument(reader);
            if (document.GetNumberOfPages() <= 0)
                throw new OperationException($"Generated PDF has no pages: {path}");
        }
        catch (OperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new OperationException($"Generated PDF cannot be opened: {path} ({ex.Message})", ex);
        }
    }

    public static void ValidateImage(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length == 0)
                throw new OperationException($"Generated image is empty: {path}");

            // .dat is the explicit raw-byte fallback and is intentionally not an image format.
            if (string.Equals(info.Extension, ".dat", StringComparison.OrdinalIgnoreCase))
                return;

            using FileStream stream = File.OpenRead(path);
            if (Image.Identify(stream) == null)
                throw new OperationException($"Generated image cannot be recognized: {path}");
        }
        catch (OperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new OperationException($"Generated image cannot be recognized: {path} ({ex.Message})", ex);
        }
    }
}
