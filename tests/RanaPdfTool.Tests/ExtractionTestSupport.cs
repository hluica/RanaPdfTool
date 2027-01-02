using System.Text;

using iText.IO.Image;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Xobject;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Tests;

/// <summary>Runtime PDF/image fixtures for the extractor tests (no committed binaries).</summary>
internal static class ExtractionTestSupport
{
    public const int JPEG_TOLERANCE = 3;

    public static byte[] CreateJpegBytes(int width, int height, Func<int, int, Rgb24> pixel, int quality = 100)
    {
        using var image = new Image<Rgb24>(width, height);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                image[x, y] = pixel(x, y);
        }

        using var stream = new MemoryStream();
        image.SaveAsJpeg(stream, new JpegEncoder { Quality = quality });
        return stream.ToArray();
    }

    public static PdfStream CreateImageStream(
        PdfDocument document,
        byte[] samples,
        PdfObject colorSpace,
        int width,
        int height,
        int bitsPerComponent = 8,
        double[]? decode = null,
        bool compress = true,
        Action<PdfStream>? afterData = null)
    {
        var stream = new PdfStream();
        _ = stream.Put(PdfName.Type, PdfName.XObject);
        _ = stream.Put(PdfName.Subtype, PdfName.Image);
        _ = stream.Put(PdfName.Width, new PdfNumber(width));
        _ = stream.Put(PdfName.Height, new PdfNumber(height));
        _ = stream.Put(PdfName.ColorSpace, colorSpace);
        _ = stream.Put(PdfName.BitsPerComponent, new PdfNumber(bitsPerComponent));
        if (decode != null)
            _ = stream.Put(PdfName.Decode, new PdfArray(decode));
        stream.SetData(samples, compress);
        if (compress)
            stream.SetCompressionLevel(9);
        afterData?.Invoke(stream);
        _ = stream.MakeIndirect(document);
        return stream;
    }

    public static PdfStream AddRawImage(
        PdfDocument document,
        PdfPage page,
        string name,
        byte[] samples,
        PdfObject colorSpace,
        int width,
        int height,
        int bitsPerComponent = 8,
        double[]? decode = null,
        bool compress = true,
        Action<PdfStream>? afterData = null)
    {
        var stream = CreateImageStream(document, samples, colorSpace, width, height, bitsPerComponent, decode, compress, afterData);
        _ = XObjects(page).Put(new PdfName(name), stream.GetIndirectReference());
        return stream;
    }

    public static PdfStream CreateStencilMask(
        PdfDocument document,
        byte[] samples,
        int width,
        int height,
        double[]? decode = null)
    {
        var stream = new PdfStream();
        _ = stream.Put(PdfName.Type, PdfName.XObject);
        _ = stream.Put(PdfName.Subtype, PdfName.Image);
        _ = stream.Put(PdfName.Width, new PdfNumber(width));
        _ = stream.Put(PdfName.Height, new PdfNumber(height));
        _ = stream.Put(PdfName.ImageMask, new PdfBoolean(true));
        _ = stream.Put(PdfName.BitsPerComponent, new PdfNumber(1));
        if (decode != null)
            _ = stream.Put(PdfName.Decode, new PdfArray(decode));
        stream.SetData(samples);
        stream.SetCompressionLevel(9);
        _ = stream.MakeIndirect(document);
        return stream;
    }

    public static string AddJpegResource(PdfDocument document, PdfPage page, byte[] jpegBytes)
    {
        _ = document;
        var image = new PdfImageXObject(ImageDataFactory.CreateJpeg(jpegBytes));
        var name = page.GetResources().AddImage(image);
        return name.ToString().TrimStart('/');
    }

    public static PdfDictionary XObjects(PdfPage page)
    {
        var resources = page.GetResources().GetPdfObject();
        var xobjects = resources.GetAsDictionary(PdfName.XObject);
        if (xobjects == null)
        {
            xobjects = new PdfDictionary();
            _ = resources.Put(PdfName.XObject, xobjects);
        }

        return xobjects;
    }

    public static void SetContent(PdfPage page, string content)
        => SetContent(page, Encoding.ASCII.GetBytes(content));

    public static void SetContent(PdfPage page, byte[] content)
    {
        var stream = page.GetContentStreamCount() > 0
            ? page.GetLastContentStream()
            : page.NewContentStreamBefore();
        stream.SetData(content, false);
    }

    public static PdfDictionary PageResources(PdfPage page) => page.GetResources().GetPdfObject();

    public static PdfStream AddForm(
        PdfDocument document,
        PdfPage page,
        string name,
        string content,
        params (string Name, PdfStream Stream)[] images)
        => AddForm(document, page, name, Encoding.ASCII.GetBytes(content), images);

    public static PdfStream AddForm(
        PdfDocument document,
        PdfPage page,
        string name,
        byte[] content,
        params (string Name, PdfStream Stream)[] images)
    {
        var resourceDictionary = new PdfDictionary();
        var xobjectDictionary = new PdfDictionary();
        foreach ((string imageName, var imageStream) in images)
            _ = xobjectDictionary.Put(new PdfName(imageName), imageStream.GetIndirectReference());
        _ = resourceDictionary.Put(PdfName.XObject, xobjectDictionary);

        var form = new PdfStream();
        _ = form.Put(PdfName.Type, PdfName.XObject);
        _ = form.Put(PdfName.Subtype, PdfName.Form);
        _ = form.Put(PdfName.BBox, new PdfArray(new double[] { 0, 0, 100, 100 }));
        _ = form.Put(PdfName.Resources, resourceDictionary);
        form.SetData(content, false);
        _ = form.MakeIndirect(document);
        _ = XObjects(page).Put(new PdfName(name), form.GetIndirectReference());
        return form;
    }

    /// <summary>Builds an inline image occurrence: q ... cm BI dict ID &lt;data&gt; EI Q.</summary>
    public static byte[] InlineImageContent(int width, int height, int components, byte[] data, double[]? decode = null, int count = 1)
    {
        string colorSpace = components switch
        {
            1 => "/DeviceGray",
            3 => "/DeviceRGB",
            4 => "/DeviceCMYK",
            _ => throw new ArgumentOutOfRangeException(nameof(components))
        };
        string decodePart = decode == null
            ? string.Empty
            : " /D [" + string.Join(' ', decode.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "]";
        string header = "q 20 0 0 20 0 0 cm\nBI /W " + width + " /H " + height + " /CS " + colorSpace + " /BPC 8" + decodePart + " ID ";
        string footer = "\nEI Q\n";

        using var buffer = new MemoryStream();
        byte[] headerBytes = Encoding.ASCII.GetBytes(header);
        byte[] footerBytes = Encoding.ASCII.GetBytes(footer);
        for (int i = 0; i < count; i++)
        {
            buffer.Write(headerBytes);
            buffer.Write(data);
            buffer.Write(footerBytes);
        }

        return buffer.ToArray();
    }

    /// <summary>Writes a valid PDF with zero pages (iText's writer forces at least one page on close).</summary>
    public static void WriteZeroPagePdf(string path)
    {
        using var stream = new MemoryStream();
        void Write(string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }

        Write("%PDF-1.4\n");
        long object1 = stream.Position;
        Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        long object2 = stream.Position;
        Write("2 0 obj\n<< /Type /Pages /Kids [] /Count 0 >>\nendobj\n");
        long xref = stream.Position;
        Write("xref\n0 3\n");
        Write("0000000000 65535 f \n");
        Write(object1.ToString("D10", System.Globalization.CultureInfo.InvariantCulture) + " 00000 n \n");
        Write(object2.ToString("D10", System.Globalization.CultureInfo.InvariantCulture) + " 00000 n \n");
        Write("trailer\n<< /Size 3 /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
        File.WriteAllBytes(path, stream.ToArray());
    }

    public static Rgba32 ReadPixel(string path, int x, int y)
    {
        using var image = Image.Load<Rgba32>(path);
        return image[x, y];
    }

    public static Image<Rgba32> Load(string path) => Image.Load<Rgba32>(path);

    public static (byte R, byte G, byte B) ExpectedWhiteComposite(byte r, byte g, byte b, int alpha)
    {
        static byte Blend(byte color, int a)
        {
            double normalized = a / 255.0;
            return (byte)Math.Clamp((int)Math.Round((normalized * color) + ((1 - normalized) * 255), MidpointRounding.AwayFromZero), 0, 255);
        }

        return (Blend(r, alpha), Blend(g, alpha), Blend(b, alpha));
    }

    public static void AssertPixelNear(Rgba32 actual, int r, int g, int b, int a = 255, int tolerance = JPEG_TOLERANCE)
    {
        Assert.InRange(Math.Abs(actual.R - r), 0, tolerance);
        Assert.InRange(Math.Abs(actual.G - g), 0, tolerance);
        Assert.InRange(Math.Abs(actual.B - b), 0, tolerance);
        if (a != 255 || actual.A != 255)
            Assert.InRange(Math.Abs(actual.A - a), 0, tolerance);
    }

    public static string[] FileNames(RanaPdfTool.Models.ExtractResult result)
        => [.. result.Files.Select(f => f.FileName).OrderBy(n => n, StringComparer.Ordinal)];

    public static string Combine(params string[] parts) => Path.Combine(parts);
}
