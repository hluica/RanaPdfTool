using System.Diagnostics;
using iText.Kernel.Colors;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using RanaPdfTool.Tests.TestFixtures;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Tests;

public sealed class RenderingTests
{
    [Fact]
    [Trait("Category", "Rendering")]
    public async Task Merge_ExifOrientation6_RendersRotatedQuadrants()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        string jpegPath = System.IO.Path.Combine(source, "oriented.jpg");
        using (var image = new Image<Rgba32>(80, 40))
        {
            PaintQuadrants(image);
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            image.Metadata.ExifProfile = exif;
            image.Metadata.HorizontalResolution = 72;
            image.Metadata.VerticalResolution = 72;
            image.Metadata.ResolutionUnits = SixLabors.ImageSharp.Metadata.PixelResolutionUnit.PixelsPerInch;
            image.Save(jpegPath, new JpegEncoder { Quality = 95 });
        }
        string pdf = temp.Combine("out.pdf");
        var merge = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", pdf);
        Assert.Equal(0, merge.ExitCode);

        string rendered = await RenderFirstPageAsync(pdf, temp, dpi: 144);
        using var result = Image.Load<Rgb24>(rendered);
        Assert.Equal(80, result.Width);
        Assert.Equal(160, result.Height);
        // Orientation 6 rotates 90 degrees clockwise:
        // new top-left=old bottom-left (blue), top-right=old top-left (red),
        // bottom-left=old bottom-right (yellow), bottom-right=old top-right (green).
        AssertColor(result[20, 40], 0, 0, 255);
        AssertColor(result[60, 40], 255, 0, 0);
        AssertColor(result[20, 120], 255, 255, 0);
        AssertColor(result[60, 120], 0, 255, 0);
    }

    [Fact]
    [Trait("Category", "Rendering")]
    public async Task Extract_NonIdentityDecode_RenderMatchesExtractedPng()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("decode.pdf");
        byte[] samples = [255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 0];
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            var page = document.AddNewPage(new PageSize(100, 100));
            _ = ExtractionTestSupport.AddRawImage(document, page, "Im1", samples, PdfName.DeviceRGB, 2, 2, decode: [1, 0, 1, 0, 1, 0]);
            ExtractionTestSupport.SetContent(page, "q 100 0 0 100 0 0 cm /Im1 Do Q\n");
        }

        string rendered = await RenderFirstPageAsync(pdf, temp, dpi: 144);
        using var renderImage = Image.Load<Rgb24>(rendered);

        string destination = temp.Combine("extract");
        var extract = await CliRunner.RunAsync(temp.Path, "extract", "-f", pdf, "-d", destination, "--raw");
        Assert.Equal(0, extract.ExitCode);
        using var extracted = Image.Load<Rgb24>(System.IO.Path.Combine(destination, "page_1_img_1.png"));

        for (int row = 0; row < 2; row++)
            for (int col = 0; col < 2; col++)
            {
                var actual = renderImage[25 + (col * 100), 25 + (row * 100)];
                var expected = extracted[col, row];
                AssertColor(actual, expected.R, expected.G, expected.B, tolerance: 6);
            }
    }

    [Fact]
    [Trait("Category", "Rendering")]
    public async Task Resize_RotatedCroppedPage_KeepsOnlyVisibleContentAndTargetWidth()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("cropped.pdf");
        _ = ResizePdfFixtures.CreatePdf(pdf, document =>
        {
            var page = ResizePdfFixtures.AddPage(document, [0, 0, 100, 200], cropBox: [0, 0, 50, 200], rotate: 90);
            var canvas = new PdfCanvas(page);
            _ = canvas.SetFillColor(new DeviceRgb(0, 255, 0)).Rectangle(0, 0, 50, 200).Fill();
            _ = canvas.SetFillColor(new DeviceRgb(0, 0, 255)).Rectangle(50, 0, 50, 200).Fill();
        });

        var resize = await CliRunner.RunAsync(temp.Path, "resize", "-f", pdf, "-s", "rendered");
        Assert.Equal(0, resize.ExitCode);
        string output = temp.Combine("cropped_rendered.pdf");
        Assert.True(File.Exists(output));

        using (var reader = new PdfReader(output))
        using (var document = new PdfDocument(reader))
        {
            var page = document.GetPage(1);
            Assert.Equal(90, page.GetRotation());
            Assert.InRange(page.GetCropBox().GetHeight(), 595.26, 595.29);
            Assert.InRange(page.GetCropBox().GetWidth(), 148.81, 148.83);
        }

        string rendered = await RenderFirstPageAsync(output, temp, dpi: 72);
        using var image = Image.Load<Rgb24>(rendered);
        var center = image[image.Width / 2, image.Height / 2];
        AssertColor(center, 0, 255, 0);
        var left = image[10, image.Height / 2];
        AssertColor(left, 0, 255, 0);
        var right = image[image.Width - 10, image.Height / 2];
        AssertColor(right, 0, 255, 0);
    }

    private static void PaintQuadrants(Image<Rgba32> image) => image.ProcessPixelRows(accessor =>
                                                                    {
                                                                        for (int y = 0; y < accessor.Height; y++)
                                                                        {
                                                                            var row = accessor.GetRowSpan(y);
                                                                            for (int x = 0; x < row.Length; x++)
                                                                            {
                                                                                row[x] = (x < image.Width / 2, y < image.Height / 2) switch
                                                                                {
                                                                                    (true, true) => new Rgba32(255, 0, 0),
                                                                                    (false, true) => new Rgba32(0, 255, 0),
                                                                                    (true, false) => new Rgba32(0, 0, 255),
                                                                                    _ => new Rgba32(255, 255, 0)
                                                                                };
                                                                            }
                                                                        }
                                                                    });

    private static void AssertColor(Rgb24 actual, int r, int g, int b, int tolerance = 10)
    {
        Assert.InRange(Math.Abs(actual.R - r), 0, tolerance);
        Assert.InRange(Math.Abs(actual.G - g), 0, tolerance);
        Assert.InRange(Math.Abs(actual.B - b), 0, tolerance);
    }

    private static async Task<string> RenderFirstPageAsync(string pdf, TemporaryDirectory temp, int dpi)
    {
        string outputPattern = temp.Combine("page-%d.png");
        var start = new ProcessStartInfo("gs")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in new[]
        {
            "-q", "-dNOPAUSE", "-dBATCH", "-dSAFER", "-dUseCropBox", "-sDEVICE=png16m", $"-r{dpi}",
            "-dFirstPage=1", "-dLastPage=1", $"-sOutputFile={outputPattern}", pdf
        })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Ghostscript is required for rendering tests.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        string err = await stderr;
        _ = await stdout;
        Assert.True(process.ExitCode == 0, $"Ghostscript failed ({process.ExitCode}): {err}");
        string rendered = temp.Combine("page-1.png");
        Assert.True(File.Exists(rendered), "Ghostscript did not produce page-1.png");
        return rendered;
    }
}
