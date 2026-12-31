using System.Diagnostics;

using iText.Kernel.Pdf;

using RanaPdfTool.Errors;
using RanaPdfTool.Models;
using RanaPdfTool.Services;
using RanaPdfTool.Services.Interfaces;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Metadata;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Tests;

public sealed class MergeIntegrationTests
{
    [Fact]
    public async Task Merge_DefaultPng_CompositesTransparencyOntoWhite()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WritePng(Path.Combine(source, "alpha.png"), 64, 64, image =>
        {
            for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                image[x, y] = x < image.Width / 2
                    ? new Rgba32(0, 0, 255, 0)
                    : new Rgba32(0, 0, 0, 128);
        });
        string destination = temp.Combine("book.pdf");

        CliResult merge = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination);
        Assert.Equal(0, merge.ExitCode);
        Assert.Contains("[SUCCESS]", merge.Stdout);

        string extracted = temp.Combine("out");
        CliResult extract = await CliRunner.RunAsync(temp.Path, "extract", "-f", destination, "-d", extracted, "--raw");
        Assert.Equal(0, extract.ExitCode);
        string file = Path.Combine(extracted, "page_1_img_1.jpg");
        Assert.True(File.Exists(file));
        using Image<Rgb24> image = Image.Load<Rgb24>(file);
        Rgb24 white = image[8, image.Height / 2];
        Rgb24 half = image[image.Width - 8, image.Height / 2];
        Assert.InRange(white.R, 250, 255);
        Assert.InRange(white.G, 250, 255);
        Assert.InRange(white.B, 250, 255);
        Assert.InRange(half.R, 124, 130);
        Assert.InRange(half.G, 124, 130);
        Assert.InRange(half.B, 124, 130);
    }

    [Fact]
    public async Task Merge_RawPng_PreservesAlphaMask()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WritePng(Path.Combine(source, "alpha.png"), 32, 32, image =>
        {
            for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                image[x, y] = x < image.Width / 2 ? new Rgba32(255, 0, 0, 0) : new Rgba32(0, 255, 0, 255);
        });
        string destination = temp.Combine("book.pdf");
        CliResult merge = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination, "--raw");
        Assert.Equal(0, merge.ExitCode);

        string extracted = temp.Combine("out");
        CliResult extract = await CliRunner.RunAsync(temp.Path, "extract", "-f", destination, "-d", extracted, "--raw");
        Assert.Equal(0, extract.ExitCode);
        string file = Path.Combine(extracted, "page_1_img_1.png");
        Assert.True(File.Exists(file));
        using Image<Rgba32> image = Image.Load<Rgba32>(file);
        Assert.Equal(0, image[4, image.Height / 2].A);
        Assert.Equal(255, image[image.Width - 4, image.Height / 2].A);
    }

    [Fact]
    public async Task Merge_Jpeg_UsesExifOrientationForPageSize_Dpi_AndPreservesDctBytes()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        string jpegPath = Path.Combine(source, "phone.jpg");
        byte[] original = WriteJpeg(jpegPath, 400, 300, image =>
        {
            image.Metadata.HorizontalResolution = 300;
            image.Metadata.VerticalResolution = 300;
            image.Metadata.ResolutionUnits = PixelResolutionUnit.PixelsPerInch;
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            image.Metadata.ExifProfile = exif;
        });
        string destination = temp.Combine("book.pdf");

        CliResult merge = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination);
        Assert.Equal(0, merge.ExitCode);
        (double width, double height, int pages) = ReadPage(destination);
        Assert.Equal(1, pages);
        Assert.InRange(width, 71.99, 72.01);
        Assert.InRange(height, 95.99, 96.01);

        string extracted = temp.Combine("out");
        CliResult extract = await CliRunner.RunAsync(temp.Path, "extract", "-f", destination, "-d", extracted, "--raw");
        Assert.Equal(0, extract.ExitCode);
        Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(extracted, "page_1_img_1.jpg")));
    }

    [Fact]
    public async Task Merge_Resize_UsesOrientedAspectRatio()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WriteJpeg(Path.Combine(source, "phone.jpg"), 400, 300, image =>
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            image.Metadata.ExifProfile = exif;
        });
        string destination = temp.Combine("book.pdf");
        CliResult merge = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination, "--resize");
        Assert.Equal(0, merge.ExitCode);
        (double width, double height, _) = ReadPage(destination);
        Assert.InRange(width, 595.26, 595.29);
        Assert.InRange(height, 595.276 * 400.0 / 300.0 - 0.02, 595.276 * 400.0 / 300.0 + 0.02);
    }

    [Fact]
    public async Task Merge_PngExifOrientation_IsAppliedInDefaultAndRawModes()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WritePng(System.IO.Path.Combine(source, "oriented.png"), 80, 40, image =>
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            image.Metadata.ExifProfile = exif;
            image.Metadata.HorizontalResolution = 72;
            image.Metadata.VerticalResolution = 72;
            image.Metadata.ResolutionUnits = PixelResolutionUnit.PixelsPerInch;
        });

        string defaultPdf = temp.Combine("default.pdf");
        string rawPdf = temp.Combine("raw.pdf");
        Assert.Equal(0, (await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", defaultPdf)).ExitCode);
        Assert.Equal(0, (await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", rawPdf, "--raw")).ExitCode);
        foreach (string pdf in new[] { defaultPdf, rawPdf })
        {
            (double width, double height, _) = ReadPage(pdf);
            Assert.InRange(width, 39.95, 40.05);
            Assert.InRange(height, 79.95, 80.05);
        }
    }

    [Fact]
    public async Task Merge_ExplicitDpiOverridesMetadata()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WriteJpeg(System.IO.Path.Combine(source, "image.jpg"), 400, 300, image =>
        {
            image.Metadata.HorizontalResolution = 300;
            image.Metadata.VerticalResolution = 300;
            image.Metadata.ResolutionUnits = PixelResolutionUnit.PixelsPerInch;
        });
        string destination = temp.Combine("book.pdf");

        CliResult result = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination, "--dpi", "72");
        Assert.Equal(0, result.ExitCode);
        (double width, double height, _) = ReadPage(destination);
        Assert.InRange(width, 399.99, 400.01);
        Assert.InRange(height, 299.99, 300.01);
    }

    [Fact]
    public async Task Merge_NoImages_WithExistingDirectoryAsFileTarget_ExitsZero()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("empty");
        _ = Directory.CreateDirectory(source);
        string occupied = temp.Combine("book.pdf");
        _ = Directory.CreateDirectory(occupied);

        CliResult result = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", occupied);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("[WARNING]", result.Stderr);
        Assert.True(Directory.Exists(occupied));
    }

    [Fact]
    public async Task Merge_AllBadImages_ExitsZero_WithWarningAndNoOutput()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "bad.jpg"), "not an image");
        string destination = temp.Combine("out", "book.pdf");

        CliResult result = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("[WARNING]", result.Stderr);
        Assert.DoesNotContain("[SUCCESS]", result.Stdout);
        Assert.False(File.Exists(destination));
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    [Fact]
    public async Task Merge_PartialFailure_ExitsOne_CommitsSuccessfulPages_AndPrintsPartial()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WriteJpeg(Path.Combine(source, "good.jpg"), 40, 30);
        await File.WriteAllTextAsync(Path.Combine(source, "bad.jpg"), "not an image");
        string destination = temp.Combine("book.pdf");

        CliResult result = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination);

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("[PARTIAL]", result.Stderr);
        Assert.DoesNotContain("[SUCCESS]", result.Stdout);
        Assert.True(File.Exists(destination));
        Assert.Equal(1, ReadPage(destination).Pages);
    }

    [Fact]
    public async Task Merge_ConflictModes_WorkEndToEnd()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WriteJpeg(Path.Combine(source, "page.jpg"), 40, 30);
        string destination = temp.Combine("book.pdf");
        await File.WriteAllTextAsync(destination, "old");

        CliResult fail = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination);
        Assert.Equal(1, fail.ExitCode);
        Assert.Equal("old", await File.ReadAllTextAsync(destination));

        CliResult rename = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination, "--on-conflict", "rename");
        Assert.Equal(0, rename.ExitCode);
        string renamed = temp.Combine("book (1).pdf");
        Assert.True(File.Exists(renamed));
        Assert.Equal("old", await File.ReadAllTextAsync(destination));
        Assert.Equal(1, ReadPage(renamed).Pages);

        CliResult overwrite = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination, "--on-conflict", "overwrite");
        Assert.Equal(0, overwrite.ExitCode);
        Assert.Equal(1, ReadPage(destination).Pages);
        Assert.True(File.Exists(renamed));
    }

    [Fact]
    public async Task Merge_SkipsSymlinkedImagesAndDirectories()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        string outside = temp.Combine("outside");
        _ = Directory.CreateDirectory(source);
        _ = Directory.CreateDirectory(outside);
        WriteJpeg(Path.Combine(source, "real.jpg"), 20, 20);
        WriteJpeg(Path.Combine(outside, "external.jpg"), 20, 20);
        File.CreateSymbolicLink(Path.Combine(source, "alias.jpg"), Path.Combine(outside, "external.jpg"));
        CreateDirectoryLink(Path.Combine(source, "linked"), outside);
        string destination = temp.Combine("book.pdf");

        CliResult result = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(1, ReadPage(destination).Pages);
        Assert.Contains("[WARNING]", result.Stderr);
        Assert.Contains("Skipped symbolic link", result.Stderr);
    }

    [Fact]
    public async Task Merge_SingleImageExceedingMemoryBudget_FailsWithoutDecodingOrOutput()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        string png = System.IO.Path.Combine(source, "large.png");
        WritePng(png, 4097, 4096, _ => { });
        string destination = temp.Combine("book.pdf");

        CliResult result = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", destination, "--memory-budget", "64");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("[WARNING]", result.Stderr);
        Assert.Contains(png, result.Stderr);
        Assert.Contains((4097L * 4096L * 4L).ToString(), result.Stderr);
        Assert.Contains((64L * 1024L * 1024L).ToString(), result.Stderr);
        Assert.DoesNotContain("[SUCCESS]", result.Stdout);
        Assert.False(File.Exists(destination));

        string rawDestination = temp.Combine("raw.pdf");
        CliResult rawResult = await CliRunner.RunAsync(temp.Path, "merge", "-s", source, "-d", rawDestination, "--raw", "--memory-budget", "64");
        Assert.Equal(0, rawResult.ExitCode);
        Assert.Contains(png, rawResult.Stderr);
        Assert.Contains((4097L * 4096L * 4L).ToString(), rawResult.Stderr);
        Assert.DoesNotContain("[SUCCESS]", rawResult.Stdout);
        Assert.False(File.Exists(rawDestination));
    }

    private static (double Width, double Height, int Pages) ReadPage(string path)
    {
        using var reader = new PdfReader(path);
        using var document = new PdfDocument(reader);
        var size = document.GetPage(1).GetPageSize();
        return (size.GetWidth(), size.GetHeight(), document.GetNumberOfPages());
    }

    private static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var start = new ProcessStartInfo("cmd.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add("mklink");
        start.ArgumentList.Add("/J");
        start.ArgumentList.Add(link);
        start.ArgumentList.Add(target);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to create a Windows junction.");
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /J failed with exit code {process.ExitCode}.");
    }

    private static byte[] WriteJpeg(string path, int width, int height, Action<Image<Rgba32>>? configure = null)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(90, 120, 150));
        configure?.Invoke(image);
        using var stream = new MemoryStream();
        image.Save(stream, new JpegEncoder { Quality = 90 });
        byte[] bytes = stream.ToArray();
        File.WriteAllBytes(path, bytes);
        return bytes;
    }

    private static void WritePng(string path, int width, int height, Action<Image<Rgba32>> configure)
    {
        using var image = new Image<Rgba32>(width, height);
        configure(image);
        image.Save(path, new PngEncoder());
    }
}
