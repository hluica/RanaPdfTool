using NaturalSort.Extension;

using RanaPdfTool.Commands;
using RanaPdfTool.Models;
using RanaPdfTool.Output;
using RanaPdfTool.Services;
using RanaPdfTool.Settings;
using RanaPdfTool.Utils;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Tests;

public sealed class ServiceContractTests
{
    [Fact]
    public async Task MergeService_DeletesConvertedTempJpegAfterEmbedding()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        using (var image = new Image<Rgba32>(40, 30, new Rgba32(200, 10, 20, 128)))
            image.Save(System.IO.Path.Combine(source, "image.png"), new PngEncoder());

        var output = new FakeCommandOutput();
        var imageService = new ImageService();
        var pdfService = new PdfService(
            new MergeImagePreparer(imageService, output),
            new ResizePdfService(output),
            new PdfImageExtractor(output),
            output);
        var scan = NodeHelper.BuildDirectoryTree(
            new DirectoryInfo(source),
            StringComparer.OrdinalIgnoreCase.WithNaturalSort());
        using PrivateTempDirectory privateTemp = PrivateTempDirectory.Create();
        string outputPdf = temp.Combine("out.pdf");

        MergeResult result = await pdfService.MergeImagesToPdfAsync(
            scan.Root, outputPdf, privateTemp.Path,
            new MergeServiceOptions(false, false, 90, null, 1024));

        Assert.Equal(1, result.PageCount);
        Assert.Empty(result.Failures);
        Assert.Empty(Directory.EnumerateFileSystemEntries(privateTemp.Path));
    }

    [Fact]
    public async Task AllCommands_PreCanceledToken_Return130_WithoutCallingService()
    {
        using var temp = new TemporaryDirectory();
        var fake = new FakePdfService
        {
            MergeHandler = (_, _, _, _, _, _) => throw new Xunit.Sdk.XunitException("merge service must not run"),
            ResizeHandler = (_, _, _, _, _) => throw new Xunit.Sdk.XunitException("resize service must not run"),
            ExtractHandler = (_, _, _, _, _) => throw new Xunit.Sdk.XunitException("extract service must not run"),
        };
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var mergeOutput = new FakeCommandOutput();
        int mergeCode = await new MergeCommand(fake, mergeOutput).ExecuteAsync(null!, new MergeSettings
        {
            SourceDir = temp.Path,
            DestDir = temp.Combine("out.pdf"),
        }, cts.Token);
        Assert.Equal(130, mergeCode);
        Assert.NotEmpty(mergeOutput.Cancellations);
        Assert.Empty(mergeOutput.Errors);

        var extractOutput = new FakeCommandOutput();
        int extractCode = await new ExtractCommand(fake, extractOutput).ExecuteAsync(null!, new ExtractSettings
        {
            FilePath = temp.Combine("in.pdf"),
            DestDir = temp.Combine("images"),
        }, cts.Token);
        Assert.Equal(130, extractCode);
        Assert.NotEmpty(extractOutput.Cancellations);

        var resizeOutput = new FakeCommandOutput();
        int resizeCode = await new ResizeCommand(fake, resizeOutput).ExecuteAsync(null!, new ResizeSettings
        {
            FilePath = temp.Combine("in.pdf"),
        }, cts.Token);
        Assert.Equal(130, resizeCode);
        Assert.NotEmpty(resizeOutput.Cancellations);
    }
}
