using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Tests;

public sealed class CommandWorkflowTests
{
    [Fact]
    public async Task Extract_TextOnlyPdf_ExitsZero_WithWarningAndNoDirectory()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("text.pdf");
        CreatePdf(pdf, 2);
        string destination = temp.Combine("images");

        CliResult result = await CliRunner.RunAsync(temp.Path, "extract", "-f", pdf, "-d", destination, "--raw");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("[WARNING]", result.Stderr);
        Assert.DoesNotContain("[SUCCESS]", result.Stdout);
        Assert.False(Directory.Exists(destination));
    }

    [Fact]
    public async Task Extract_ConflictModes_ApplyToEveryOutputFile()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WriteJpeg(System.IO.Path.Combine(source, "one.jpg"), 30, 30);
        WriteJpeg(System.IO.Path.Combine(source, "two.jpg"), 30, 30);
        string pdf = temp.Combine("book.pdf");
        CliResult merge = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", pdf);
        Assert.Equal(0, merge.ExitCode);

        string destination = temp.Combine("images");
        CliResult first = await CliRunner.RunAsync(temp.Path, "extract", "-f", pdf, "-d", destination, "--raw");
        Assert.Equal(0, first.ExitCode);
        string firstTarget = System.IO.Path.Combine(destination, "page_1_img_1.jpg");
        string secondTarget = System.IO.Path.Combine(destination, "page_2_img_1.jpg");
        Assert.True(File.Exists(firstTarget));
        Assert.True(File.Exists(secondTarget));
        await File.WriteAllTextAsync(firstTarget, "sentinel");
        File.Delete(secondTarget);

        CliResult fail = await CliRunner.RunAsync(temp.Path, "extract", "-f", pdf, "-d", destination, "--raw");
        Assert.Equal(1, fail.ExitCode);
        Assert.Equal("sentinel", await File.ReadAllTextAsync(firstTarget));
        Assert.False(File.Exists(secondTarget));

        CliResult rename = await CliRunner.RunAsync(temp.Path, "extract", "-f", pdf, "-d", destination, "--raw", "--on-conflict", "rename");
        Assert.Equal(0, rename.ExitCode);
        Assert.Equal("sentinel", await File.ReadAllTextAsync(firstTarget));
        Assert.True(File.Exists(System.IO.Path.Combine(destination, "page_1_img_1 (1).jpg")));
        Assert.True(File.Exists(secondTarget));

        CliResult overwrite = await CliRunner.RunAsync(temp.Path, "extract", "-f", pdf, "-d", destination, "--raw", "--on-conflict", "overwrite");
        Assert.Equal(0, overwrite.ExitCode);
        Assert.NotEqual("sentinel", await File.ReadAllTextAsync(firstTarget));
        using Image<Rgb24> image = Image.Load<Rgb24>(firstTarget);
        Assert.True(image.Width > 0);
    }

    [Fact]
    public async Task Resize_ConflictModes_AndSuffix_WorkEndToEnd()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("book.pdf");
        CreatePdf(pdf, 1);
        string defaultOutput = temp.Combine("book_resized.pdf");
        await File.WriteAllTextAsync(defaultOutput, "sentinel");

        CliResult fail = await CliRunner.RunAsync(temp.Path, "resize", "-f", pdf);
        Assert.Equal(1, fail.ExitCode);
        Assert.Equal("sentinel", await File.ReadAllTextAsync(defaultOutput));
        Assert.DoesNotContain("[SUCCESS]", fail.Stdout);

        CliResult rename = await CliRunner.RunAsync(temp.Path, "resize", "-f", pdf, "--on-conflict", "rename");
        Assert.Equal(0, rename.ExitCode);
        string renamed = temp.Combine("book_resized (1).pdf");
        Assert.True(File.Exists(renamed));
        Assert.Equal("sentinel", await File.ReadAllTextAsync(defaultOutput));
        Assert.InRange(ReadPageWidth(renamed), 595.26, 595.29);

        CliResult overwriteOutput = await CliRunner.RunAsync(temp.Path, "resize", "-f", pdf, "--on-conflict", "overwrite");
        Assert.Equal(0, overwriteOutput.ExitCode);
        Assert.NotEqual("sentinel", await File.ReadAllTextAsync(defaultOutput));
        Assert.InRange(ReadPageWidth(defaultOutput), 595.26, 595.29);

        await File.WriteAllTextAsync(defaultOutput, "suffix-sentinel");
        CliResult overwriteInput = await CliRunner.RunAsync(temp.Path, "resize", "-f", pdf, "--overwrite");
        Assert.Equal(0, overwriteInput.ExitCode);
        Assert.InRange(ReadPageWidth(pdf), 595.26, 595.29);
        Assert.Equal("suffix-sentinel", await File.ReadAllTextAsync(defaultOutput));
    }

    [Fact]
    public async Task Resize_OverwriteSymlink_ReplacesTargetAndKeepsLink()
    {
        using var temp = new TemporaryDirectory();
        string target = temp.Combine("target.pdf");
        string link = temp.Combine("link.pdf");
        CreatePdf(target, 1);
        File.CreateSymbolicLink(link, target);

        CliResult result = await CliRunner.RunAsync(temp.Path, "resize", "-f", link, "--overwrite");

        Assert.Equal(0, result.ExitCode);
        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.InRange(ReadPageWidth(target), 595.26, 595.29);
        Assert.False(File.Exists(temp.Combine("link_resized.pdf")));
    }

    [Fact]
    public async Task Merge_QuietAndVerbose_ControlStreams()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WriteJpeg(System.IO.Path.Combine(source, "page.jpg"), 30, 30);

        string quietDestination = temp.Combine("quiet.pdf");
        CliResult quiet = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", quietDestination, "--quiet");
        Assert.Equal(0, quiet.ExitCode);
        Assert.Equal(string.Empty, quiet.Stdout);
        Assert.Equal(string.Empty, quiet.Stderr);
        Assert.True(File.Exists(quietDestination));

        string verboseDestination = temp.Combine("verbose.pdf");
        CliResult verbose = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", verboseDestination, "--verbose");
        Assert.Equal(0, verbose.ExitCode);
        Assert.Contains("page.jpg: start", verbose.Stderr);
        Assert.Contains("page.jpg: ok", verbose.Stderr);
        Assert.DoesNotContain("page.jpg: start", verbose.Stdout);
    }

    [Fact]
    public async Task ExtractAndResize_Verbose_ReportPerItemToStderr()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WriteJpeg(System.IO.Path.Combine(source, "page.jpg"), 30, 30);
        string pdf = temp.Combine("book.pdf");
        Assert.Equal(0, (await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", pdf)).ExitCode);

        string destination = temp.Combine("images");
        CliResult extract = await CliRunner.RunAsync(temp.Path, "extract", "-f", pdf, "-d", destination, "--verbose", "--raw");
        Assert.Equal(0, extract.ExitCode);
        Assert.Contains("page_1_img_1: start", extract.Stderr);
        Assert.Contains("page_1_img_1: ok", extract.Stderr);

        CliResult resize = await CliRunner.RunAsync(temp.Path, "resize", "-f", pdf, "--verbose");
        Assert.Equal(0, resize.ExitCode);
        Assert.Contains($"{pdf}: page 1: start", resize.Stderr);
        Assert.Contains($"{pdf}: page 1: ok", resize.Stderr);
    }

    private static void CreatePdf(string path, int pageCount)
    {
        using var writer = new PdfWriter(path);
        using var document = new PdfDocument(writer);
        for (int i = 0; i < pageCount; i++)
        {
            PdfPage page = document.AddNewPage(new PageSize(612, 792));
            var canvas = new PdfCanvas(page);
            canvas.Rectangle(20, 20, 100, 100).Fill();
        }
    }

    private static double ReadPageWidth(string path)
    {
        using var reader = new PdfReader(path);
        using var document = new PdfDocument(reader);
        return document.GetPage(1).GetPageSize().GetWidth();
    }

    private static void WriteJpeg(string path, int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(100, 120, 140));
        image.Save(path, new JpegEncoder { Quality = 90 });
    }
}
