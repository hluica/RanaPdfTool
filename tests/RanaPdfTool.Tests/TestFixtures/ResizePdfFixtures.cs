using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

namespace RanaPdfTool.Tests;

/// <summary>Self-contained temporary directory for resize tests.</summary>
internal sealed class ResizeTempDirectory : IDisposable
{
    public ResizeTempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ranapdf-resize-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
        catch
        {
        }
    }
}

/// <summary>Low-level PDF builders shared by the resize service tests.</summary>
internal static class ResizePdfFixtures
{
    public static PdfName N(string name) => new(name);

    public static PdfNumber Num(double value)
    {
        string text = value == 0 ? "0" : value.ToString("0.#################", System.Globalization.CultureInfo.InvariantCulture);
        return new PdfNumber(System.Text.Encoding.ASCII.GetBytes(text));
    }

    public static PdfArray Ar(params double[] values)
    {
        var array = new PdfArray();
        foreach (double value in values)
            array.Add(Num(value));
        return array;
    }

    public static PdfArray Objects(params PdfObject[] objects)
    {
        var array = new PdfArray();
        foreach (PdfObject item in objects)
            array.Add(item);
        return array;
    }

    public static PdfDictionary Dict(params (string Key, PdfObject Value)[] entries)
    {
        var dictionary = new PdfDictionary();
        foreach (var (key, value) in entries)
            dictionary.Put(N(key), value);
        return dictionary;
    }

    public static string CreatePdf(string path, Action<PdfDocument> build)
    {
        using var writer = new PdfWriter(path);
        using var document = new PdfDocument(writer);
        build(document);
        return path;
    }

    public static string CreateZeroPagePdf(string path)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append("%PDF-1.7\n");
        var offsets = new List<int>();
        void AppendObject(string body)
        {
            offsets.Add(System.Text.Encoding.ASCII.GetByteCount(builder.ToString()));
            builder.Append(body);
        }

        AppendObject("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        AppendObject("2 0 obj\n<< /Type /Pages /Kids [] /Count 0 >>\nendobj\n");
        int xrefOffset = System.Text.Encoding.ASCII.GetByteCount(builder.ToString());
        builder.Append("xref\n0 3\n0000000000 65535 f \n");
        foreach (int offset in offsets)
            builder.Append(offset.ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        builder.Append("trailer\n<< /Size 3 /Root 1 0 R >>\nstartxref\n").Append(xrefOffset).Append("\n%%EOF\n");
        File.WriteAllText(path, builder.ToString(), System.Text.Encoding.ASCII);
        return path;
    }

    public static string CreateEncryptedPdf(
        string path,
        string userPassword,
        string ownerPassword,
        Action<PdfDocument> build)
    {
        var properties = new WriterProperties().SetStandardEncryption(
            System.Text.Encoding.UTF8.GetBytes(userPassword),
            System.Text.Encoding.UTF8.GetBytes(ownerPassword),
            EncryptionConstants.ALLOW_PRINTING,
            EncryptionConstants.ENCRYPTION_AES_256);
        using var writer = new PdfWriter(path, properties);
        using var document = new PdfDocument(writer);
        build(document);
        return path;
    }

    public static PdfPage AddPage(
        PdfDocument document,
        double[] mediaBox,
        double[]? cropBox = null,
        double[]? trimBox = null,
        double[]? bleedBox = null,
        double[]? artBox = null,
        double? rotate = null,
        double? userUnit = null)
    {
        PdfPage page = document.AddNewPage();
        PdfDictionary dictionary = page.GetPdfObject();
        dictionary.Remove(PdfName.CropBox);
        dictionary.Remove(PdfName.TrimBox);
        dictionary.Remove(PdfName.BleedBox);
        dictionary.Remove(PdfName.ArtBox);
        dictionary.Remove(PdfName.Rotate);
        dictionary.Remove(PdfName.UserUnit);
        dictionary.Put(PdfName.MediaBox, Ar(mediaBox));
        if (cropBox is not null) dictionary.Put(PdfName.CropBox, Ar(cropBox));
        if (trimBox is not null) dictionary.Put(PdfName.TrimBox, Ar(trimBox));
        if (bleedBox is not null) dictionary.Put(PdfName.BleedBox, Ar(bleedBox));
        if (artBox is not null) dictionary.Put(PdfName.ArtBox, Ar(artBox));
        if (rotate.HasValue) dictionary.Put(PdfName.Rotate, Num(rotate.Value));
        if (userUnit.HasValue) dictionary.Put(PdfName.UserUnit, Num(userUnit.Value));
        return page;
    }

    public static void DrawLine(PdfPage page)
    {
        var canvas = new PdfCanvas(page);
        canvas.MoveTo(5, 5).LineTo(50, 50).Stroke();
    }

    public static void DrawSecondContentStream(PdfPage page)
    {
        var canvas = new PdfCanvas(page.NewContentStreamAfter(), page.GetResources(), page.GetDocument());
        canvas.MoveTo(10, 10).LineTo(20, 20).Stroke();
        return;
    }

    public static void AddAnnotation(PdfPage page, PdfDictionary annotation)
    {
        PdfDictionary dictionary = page.GetPdfObject();
        PdfArray? annotations = dictionary.GetAsArray(PdfName.Annots);
        if (annotations is null)
        {
            annotations = new PdfArray();
            dictionary.Put(PdfName.Annots, annotations);
        }

        annotations.Add(annotation);
    }

    public static PdfDictionary? FindAnnotation(PdfPage page, string subtype)
    {
        PdfArray? annotations = page.GetPdfObject().GetAsArray(PdfName.Annots);
        if (annotations is null)
            return null;
        for (int i = 0; i < annotations.Size(); i++)
        {
            PdfDictionary? annotation = annotations.GetAsDictionary(i);
            if (annotation is not null && N(subtype).Equals(annotation.GetAsName(PdfName.Subtype)))
                return annotation;
        }

        return null;
    }

    public static double[] ReadBox(PdfDictionary dictionary, PdfName key)
    {
        PdfArray? array = dictionary.GetAsArray(key);
        Assert.NotNull(array);
        return array.ToDoubleArray();
    }

    public static double[] ReadNumbers(PdfObject? value)
    {
        var array = Assert.IsType<PdfArray>(value);
        return array.ToDoubleArray();
    }

    public static double[] ReadNumberArray(PdfObject? value, int expectedLength)
    {
        double[] numbers = ReadNumbers(value);
        Assert.Equal(expectedLength, numbers.Length);
        return numbers;
    }

    public static PdfArray ReadArray(PdfObject? value) => Assert.IsType<PdfArray>(value);

    public static void AssertClose(double expected, double actual, double tolerance = 0.01)
        => Assert.InRange(actual, expected - tolerance, expected + tolerance);

    public static void AssertClose(double[] expected, double[] actual, double tolerance = 0.01)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            AssertClose(expected[i], actual[i], tolerance);
    }
}
