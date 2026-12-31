using System.IO.Compression;
using System.Text;

using iText.Kernel.Pdf;

using RanaPdfTool.Models;
using RanaPdfTool.Services;

using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Tests;

public sealed class ExtractionFixtureTests
{
    private static Task<ExtractResult> RunAsync(string pdfPath, string stagingDirectory, bool raw = true)
        => new PdfImageExtractor().ExtractAsync(
            pdfPath,
            stagingDirectory,
            new ExtractServiceOptions(90, raw, null),
            null,
            CancellationToken.None);

    private static byte[] Rgb(params (byte R, byte G, byte B)[] pixels)
    {
        var data = new byte[pixels.Length * 3];
        for (int i = 0; i < pixels.Length; i++)
        {
            data[i * 3] = pixels[i].R;
            data[i * 3 + 1] = pixels[i].G;
            data[i * 3 + 2] = pixels[i].B;
        }

        return data;
    }

    internal static byte[] BuildOrderingFixture(string pdfPath)
    {
        byte[] grayInline = [100, 150, 200, 250];
        using var document = new PdfDocument(new PdfWriter(pdfPath));
        PdfPage page = document.AddNewPage();
        PdfStream imageA = ExtractionTestSupport.CreateImageStream(document, Rgb((255, 0, 0), (255, 0, 0), (255, 0, 0), (255, 0, 0)), PdfName.DeviceRGB, 2, 2);
        PdfStream imageB = ExtractionTestSupport.CreateImageStream(document, Rgb((0, 255, 0), (0, 255, 0), (0, 255, 0), (0, 255, 0)), PdfName.DeviceRGB, 2, 2);
        PdfStream unused = ExtractionTestSupport.CreateImageStream(document, Rgb((0, 0, 255), (0, 0, 255), (0, 0, 255), (0, 0, 255)), PdfName.DeviceRGB, 2, 2);
        ExtractionTestSupport.XObjects(page).Put(new PdfName("ImA"), imageA.GetIndirectReference());
        ExtractionTestSupport.XObjects(page).Put(new PdfName("ImB"), imageB.GetIndirectReference());
        ExtractionTestSupport.XObjects(page).Put(new PdfName("Unused"), unused.GetIndirectReference());

        byte[] formContent = BuildFormContent();
        ExtractionTestSupport.AddForm(document, page, "Fm1", formContent, ("ImB", imageB), ("ImA", imageA));

        PdfStream mask = ExtractionTestSupport.CreateStencilMask(document, [0xF0], 4, 2);
        ExtractionTestSupport.XObjects(page).Put(new PdfName("Mask1"), mask.GetIndirectReference());

        ExtractionTestSupport.SetContent(
            page,
            "/ImA Do\n/Fm1 Do\n/ImA Do\n/Mask1 Do\n");

        PdfPage page2 = document.AddNewPage();
        ExtractionTestSupport.XObjects(page2).Put(new PdfName("ImA"), imageA.GetIndirectReference());
        ExtractionTestSupport.SetContent(page2, "/ImA Do\n");
        return grayInline;
    }

    private static byte[] BuildFormContent()
    {
        using var buffer = new MemoryStream();
        buffer.Write(Encoding.ASCII.GetBytes("/ImB Do\n/ImA Do\n"));
        buffer.Write(ExtractionTestSupport.InlineImageContent(2, 2, 1, [100, 150, 200, 250]));
        return buffer.ToArray();
    }

    [Fact]
    public async Task Content_stream_order_forms_inline_dedup_imagmask_and_unused_resources_are_followed()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("ordering.pdf");
        BuildOrderingFixture(pdf);

        ExtractResult result = await RunAsync(pdf, temp.Combine("staging"), raw: true);
        Assert.Equal(2, result.PageCount);
        Assert.Equal(4, result.ExtractedCount);
        Assert.Empty(result.Failures);
        Assert.Equal(
            ["page_1_img_1.png", "page_1_img_2.png", "page_1_img_3.png", "page_2_img_1.png"],
            ExtractionTestSupport.FileNames(result));

        var byName = result.Files.ToDictionary(f => f.FileName, f => f.StagedPath, StringComparer.Ordinal);
        Rgba32 first = ExtractionTestSupport.ReadPixel(byName["page_1_img_1.png"], 0, 0);
        Assert.Equal((255, 0, 0), (first.R, first.G, first.B));
        Rgba32 second = ExtractionTestSupport.ReadPixel(byName["page_1_img_2.png"], 0, 0);
        Assert.Equal((0, 255, 0), (second.R, second.G, second.B));
        Rgba32 third = ExtractionTestSupport.ReadPixel(byName["page_1_img_3.png"], 0, 0);
        Assert.Equal((100, 100, 100), (third.R, third.G, third.B));
        Rgba32 page2 = ExtractionTestSupport.ReadPixel(byName["page_2_img_1.png"], 0, 0);
        Assert.Equal((255, 0, 0), (page2.R, page2.G, page2.B));
        Assert.DoesNotContain(result.Files, f => f.FileName.Contains("img_4", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Inline_images_are_exported_once_per_occurrence()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("inline.pdf");
        byte[] inline = ExtractionTestSupport.InlineImageContent(2, 2, 1, [100, 150, 200, 250], count: 2);
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            ExtractionTestSupport.SetContent(page, inline);
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("staging"), raw: true);
        Assert.Equal(2, result.ExtractedCount);
        Assert.Empty(result.Failures);
        Assert.Equal(["page_1_img_1.png", "page_1_img_2.png"], ExtractionTestSupport.FileNames(result));
        Assert.Equal((100, 100, 100), (ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 0, 0).R, ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 0, 0).G, ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 0, 0).B));
    }

    [Fact]
    public async Task Inline_gray_data_starting_with_whitespace_byte_is_preserved()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("inline-whitespace.pdf");
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            ExtractionTestSupport.SetContent(page, ExtractionTestSupport.InlineImageContent(2, 2, 1, [10, 20, 30, 40]));
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("staging"), raw: true);

        Assert.Equal(1, result.ExtractedCount);
        Assert.Empty(result.Failures);
        Rgba32 first = ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 0, 0);
        Rgba32 second = ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 1, 0);
        Rgba32 third = ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 0, 1);
        Rgba32 fourth = ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 1, 1);
        Assert.Equal((10, 10, 10), (first.R, first.G, first.B));
        Assert.Equal((20, 20, 20), (second.R, second.G, second.B));
        Assert.Equal((30, 30, 30), (third.R, third.G, third.B));
        Assert.Equal((40, 40, 40), (fourth.R, fourth.G, fourth.B));
    }

    [Fact]
    public async Task Inline_flate_compressed_image_is_decoded()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("inline-flate.pdf");
        byte[] compressed;
        using (var buffer = new MemoryStream())
        {
            using (var zlib = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write([10, 20, 30, 40]);
            compressed = buffer.ToArray();
        }

        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            byte[] prefix = Encoding.ASCII.GetBytes("q 20 0 0 20 0 0 cm\nBI /W 2 /H 2 /CS /G /BPC 8 /F /Fl ID ");
            byte[] suffix = Encoding.ASCII.GetBytes("\nEI Q\n");
            byte[] content = [.. prefix, .. compressed, .. suffix];
            ExtractionTestSupport.SetContent(page, content);
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("staging"));

        Assert.Equal(1, result.ExtractedCount);
        Assert.Empty(result.Failures);
        Assert.Equal((10, 10, 10), (ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 0, 0).R, ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 0, 0).G, ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 0, 0).B));
    }

    [Fact]
    public async Task Inline_rgb_images_are_decoded()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("inline-rgb.pdf");
        byte[] inline = ExtractionTestSupport.InlineImageContent(2, 2, 3, [255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 0]);
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            ExtractionTestSupport.SetContent(page, inline);
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("staging"), raw: true);
        Assert.Equal(["page_1_img_1.png"], ExtractionTestSupport.FileNames(result));
        Rgba32 pixel = ExtractionTestSupport.ReadPixel(result.Files[0].StagedPath, 0, 0);
        Assert.Equal((255, 0, 0), (pixel.R, pixel.G, pixel.B));
    }

    [Fact]
    public async Task Shared_xobject_aliases_export_once_per_page_and_again_on_next_page()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("aliases.pdf");
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfStream shared = ExtractionTestSupport.CreateImageStream(document, Rgb((10, 200, 30), (10, 200, 30), (10, 200, 30), (10, 200, 30)), PdfName.DeviceRGB, 2, 2);
            PdfPage page1 = document.AddNewPage();
            ExtractionTestSupport.XObjects(page1).Put(new PdfName("LogoA"), shared.GetIndirectReference());
            ExtractionTestSupport.XObjects(page1).Put(new PdfName("LogoB"), shared.GetIndirectReference());
            ExtractionTestSupport.SetContent(page1, "/LogoA Do\n/LogoB Do\n");

            PdfPage page2 = document.AddNewPage();
            ExtractionTestSupport.XObjects(page2).Put(new PdfName("LogoB"), shared.GetIndirectReference());
            ExtractionTestSupport.SetContent(page2, "/LogoB Do\n");
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("staging"), raw: true);
        Assert.Equal(2, result.ExtractedCount);
        Assert.Equal(["page_1_img_1.png", "page_2_img_1.png"], ExtractionTestSupport.FileNames(result));
    }

    [Fact]
    public async Task Circular_form_reference_warns_and_does_not_recurse_forever()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("circular.pdf");
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            PdfStream imageA = ExtractionTestSupport.CreateImageStream(document, Rgb((255, 0, 0), (255, 0, 0), (255, 0, 0), (255, 0, 0)), PdfName.DeviceRGB, 2, 2);
            PdfStream imageB = ExtractionTestSupport.CreateImageStream(document, Rgb((0, 0, 255), (0, 0, 255), (0, 0, 255), (0, 0, 255)), PdfName.DeviceRGB, 2, 2);
            PdfStream form2 = ExtractionTestSupport.AddForm(document, page, "Fm2", "/ImB Do\n", ("ImB", imageB));
            PdfStream form1 = ExtractionTestSupport.AddForm(document, page, "Fm1", "/ImA Do\n/Fm2 Do\n", ("ImA", imageA), ("Fm2", form2));
            form1.GetAsDictionary(PdfName.Resources)!.GetAsDictionary(PdfName.XObject)!.Put(new PdfName("Fm1"), form1.GetIndirectReference());
            form2.GetAsDictionary(PdfName.Resources)!.GetAsDictionary(PdfName.XObject)!.Put(new PdfName("Fm1"), form1.GetIndirectReference());
            form2.SetData(Encoding.ASCII.GetBytes("/ImB Do\n/Fm1 Do\n"), false);
            ExtractionTestSupport.SetContent(page, "/Fm1 Do\n");
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("staging"), raw: true);
        Assert.Equal(["page_1_img_1.png", "page_1_img_2.png"], ExtractionTestSupport.FileNames(result));
        Assert.Empty(result.Failures);
        Assert.Contains(result.Warnings, w => w.Contains("circular", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Two_runs_produce_identical_file_sets_and_bytes()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("deterministic.pdf");
        BuildOrderingFixture(pdf);

        ExtractResult first = await RunAsync(pdf, temp.Combine("first"), raw: true);
        ExtractResult second = await RunAsync(pdf, temp.Combine("second"), raw: true);
        Assert.Equal(ExtractionTestSupport.FileNames(first), ExtractionTestSupport.FileNames(second));
        foreach ((GeneratedFile a, GeneratedFile b) in first.Files.Zip(second.Files))
        {
            Assert.Equal(a.FileName, b.FileName);
            Assert.Equal(await File.ReadAllBytesAsync(a.StagedPath), await File.ReadAllBytesAsync(b.StagedPath));
        }
    }

    [Fact]
    public async Task Image_inside_form_shares_page_dedup_with_direct_paint_and_cross_page_exports_again()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("form-dedup.pdf");
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            PdfStream image = ExtractionTestSupport.CreateImageStream(document, Rgb((1, 2, 3), (1, 2, 3), (1, 2, 3), (1, 2, 3)), PdfName.DeviceRGB, 2, 2);
            ExtractionTestSupport.XObjects(page).Put(new PdfName("ImA"), image.GetIndirectReference());
            ExtractionTestSupport.AddForm(document, page, "Fm1", "/ImA Do\n", ("ImA", image));
            ExtractionTestSupport.SetContent(page, "/ImA Do\n/Fm1 Do\n");

            PdfPage page2 = document.AddNewPage();
            ExtractionTestSupport.XObjects(page2).Put(new PdfName("ImA"), image.GetIndirectReference());
            ExtractionTestSupport.SetContent(page2, "/ImA Do\n");
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("staging"), raw: true);
        Assert.Equal(["page_1_img_1.png", "page_2_img_1.png"], ExtractionTestSupport.FileNames(result));
    }

    [Fact]
    public async Task Unused_resources_only_pdf_yields_no_files_and_no_staging()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("unused.pdf");
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            ExtractionTestSupport.AddRawImage(document, page, "Im1", Rgb((255, 0, 0), (255, 0, 0), (255, 0, 0), (255, 0, 0)), PdfName.DeviceRGB, 2, 2);
            ExtractionTestSupport.SetContent(page, "q 0 0 10 10 re f Q\n");
        }

        string staging = temp.Combine("staging");
        ExtractResult result = await RunAsync(pdf, staging, raw: true);
        Assert.Equal(0, result.ExtractedCount);
        Assert.Empty(result.Files);
        Assert.Empty(result.Failures);
        Assert.NotEmpty(result.Warnings);
        Assert.False(Directory.Exists(staging));
    }
}
