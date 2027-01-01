using iText.Kernel.Pdf;
using PageSize = iText.Kernel.Geom.PageSize;

using RanaPdfTool.Commands;
using RanaPdfTool.Models;
using RanaPdfTool.Output;
using RanaPdfTool.Services;
using RanaPdfTool.Settings;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

using Spectre.Console;

namespace RanaPdfTool.Tests;

public sealed class ProgressUiTests
{
    [Fact]
    public void OutputCapabilitiesRespectRedirectNoColorAndDumbTerminal()
    {
        Assert.True(ConsoleOutputCapabilities.ShouldUseColor(isRedirected: false, noColor: null, term: "xterm-256color"));
        Assert.True(ConsoleOutputCapabilities.ShouldUseColor(isRedirected: false, noColor: "", term: null));
        Assert.False(ConsoleOutputCapabilities.ShouldUseColor(isRedirected: true, noColor: null, term: null));
        Assert.False(ConsoleOutputCapabilities.ShouldUseColor(isRedirected: false, noColor: "1", term: null));
        Assert.False(ConsoleOutputCapabilities.ShouldUseColor(isRedirected: false, noColor: null, term: "dumb"));
        Assert.False(ConsoleOutputCapabilities.ShouldUseColor(isRedirected: false, noColor: null, term: "DUMB"));
    }

    [Fact]
    public void CapabilityFactoryRequiresTerminalAndColor()
    {
        using var writer = new StringWriter();

        IAnsiConsole defaultConsole = ConsoleOutputFactory.Create(writer, useColor: true, interactive: false);
        IAnsiConsole interactiveConsole = ConsoleOutputFactory.Create(writer, useColor: true, interactive: true);

        Assert.False(defaultConsole.Profile.Capabilities.Interactive);
        Assert.True(interactiveConsole.Profile.Capabilities.Interactive);
        Assert.False(ProgressUiFactory.CreateForStdout(writer, isTerminal: false, useColor: true, terminalWidth: 80).IsEnabled);
        Assert.False(ProgressUiFactory.CreateForStdout(writer, isTerminal: true, useColor: false, terminalWidth: 80).IsEnabled);
        Assert.True(ProgressUiFactory.CreateForStdout(writer, isTerminal: true, useColor: true, terminalWidth: 80).IsEnabled);
    }

    [Fact]
    public async Task NonInteractiveOrNoColorProgressWritesNothing()
    {
        using var noColorWriter = new StringWriter();
        var noColorUi = new SpectreProgressUi(ConsoleOutputFactory.CreateProgress(noColorWriter, useColor: false, terminalWidth: 80));
        Assert.False(noColorUi.IsEnabled);
        int noColorResult = await noColorUi.RunAsync("Inspecting", 2, handle =>
        {
            handle.Advance();
            return Task.FromResult(5);
        });
        Assert.Equal(5, noColorResult);
        Assert.Equal(string.Empty, noColorWriter.ToString());

        using var nonInteractiveWriter = new StringWriter();
        var nonInteractiveUi = new SpectreProgressUi(ConsoleOutputFactory.Create(nonInteractiveWriter, useColor: true, interactive: false));
        Assert.False(nonInteractiveUi.IsEnabled);
        int nonInteractiveResult = await nonInteractiveUi.RunAsync("Inspecting", 2, handle =>
        {
            handle.Advance();
            return Task.FromResult(6);
        });
        Assert.Equal(6, nonInteractiveResult);
        Assert.Equal(string.Empty, nonInteractiveWriter.ToString());
    }

    [Fact]
    public async Task SpectreProgressRendersAndRestoresCursor()
    {
        using var writer = new StringWriter();
        var ui = new SpectreProgressUi(ConsoleOutputFactory.CreateProgress(writer, useColor: true, terminalWidth: 80));

        int result = await ui.RunAsync("Inspecting", 2, async handle =>
        {
            handle.Advance();
            await Task.Delay(220);
            handle.Advance();
            return 7;
        });

        string raw = writer.ToString();
        Assert.Equal(7, result);
        Assert.Contains("Inspecting", raw, StringComparison.Ordinal);
        Assert.Contains("\u001b[", raw, StringComparison.Ordinal);
        Assert.Contains("\u001b[?25l", raw, StringComparison.Ordinal);
        Assert.EndsWith("\u001b[?25h", raw.TrimEnd(), StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b[38;5;", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b[38;2;", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IndeterminateStageShowsNoFakePercentage()
    {
        using var writer = new StringWriter();
        var ui = new SpectreProgressUi(ConsoleOutputFactory.CreateProgress(writer, useColor: true, terminalWidth: 80));

        int result = await ui.RunAsync("Scanning", null, async _ =>
        {
            await Task.Delay(220);
            return 9;
        });

        string raw = writer.ToString();
        Assert.Equal(9, result);
        Assert.Contains("Scanning", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("%", raw, StringComparison.Ordinal);
        Assert.EndsWith("\u001b[?25h", raw.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SpectreProgressCleansUpBeforePropagatingCancellation()
    {
        using var writer = new StringWriter();
        var ui = new SpectreProgressUi(ConsoleOutputFactory.CreateProgress(writer, useColor: true, terminalWidth: 80));

        await Assert.ThrowsAsync<OperationCanceledException>(() => ui.RunAsync<int>("Processing", 2, async handle =>
        {
            handle.Advance();
            await Task.Delay(160);
            throw new OperationCanceledException();
        }));

        string raw = writer.ToString();
        Assert.Contains("Processing", raw, StringComparison.Ordinal);
        Assert.Contains("\u001b[?25l", raw, StringComparison.Ordinal);
        Assert.EndsWith("\u001b[?25h", raw.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConsoleCommandOutputDisablesProgressForQuietAndVerbose()
    {
        using var writer = new StringWriter();
        var progress = new RecordingProgressUi();
        var output = new ConsoleCommandOutput(
            ConsoleOutputFactory.Create(writer, useColor: true, interactive: true),
            ConsoleOutputFactory.Create(writer, useColor: true, interactive: true),
            progress);

        foreach ((bool verbose, bool quiet) in new[] { (true, false), (false, true) })
        {
            output.Configure(verbose, quiet);
            int result = await output.RunStageAsync("Stage", 2, handle =>
            {
                handle.Advance();
                return Task.FromResult(3);
            });
            Assert.Equal(3, result);
            Assert.Equal(0, progress.RunCalls);
        }

        output.Configure(false, false);
        int enabledResult = await output.RunStageAsync("Stage", 2, handle =>
        {
            handle.Advance();
            return Task.FromResult(4);
        });
        Assert.Equal(4, enabledResult);
        Assert.Equal(1, progress.RunCalls);
    }

    [Fact]
    public async Task MergeCommandReportsScanPrepareAndComposeStages()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        WriteJpeg(Path.Combine(source, "one.jpg"), 40, 30);
        WriteJpeg(Path.Combine(source, "two.jpg"), 40, 30);
        File.WriteAllText(Path.Combine(source, "bad.jpg"), "not an image");
        string pdf = temp.Combine("book.pdf");

        var output = new FakeCommandOutput();
        var pdfService = new PdfService(
            new MergeImagePreparer(new ImageService(), output),
            new ResizePdfService(output),
            new PdfImageExtractor(output),
            output);

        int code = await new MergeCommand(pdfService, output).ExecuteAsync(
            null!,
            new MergeSettings { SourceDir = source, DestDir = pdf },
            CancellationToken.None);

        Assert.Equal(1, code);
        Assert.True(File.Exists(pdf));
        Assert.Collection(
            output.Stages,
            stage =>
            {
                Assert.Equal("Scanning", stage.Description);
                Assert.Null(stage.Total);
                Assert.Equal(0, stage.Advances);
                Assert.True(stage.Completed);
            },
            stage =>
            {
                Assert.Equal("Preparing images", stage.Description);
                Assert.Equal(3, stage.Total);
                Assert.Equal(3, stage.Advances);
                Assert.True(stage.Completed);
            },
            stage =>
            {
                Assert.Equal("Composing PDF", stage.Description);
                Assert.Equal(2, stage.Total);
                Assert.Equal(2, stage.Advances);
                Assert.True(stage.Completed);
            });
    }

    [Fact]
    public async Task ExtractServiceReportsPageStage()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("blank.pdf");
        CreatePdf(pdf, 2);
        string staging = temp.Combine("staging");
        var output = new FakeCommandOutput();

        ExtractResult result = await new PdfImageExtractor(output).ExtractAsync(
            pdf,
            staging,
            new ExtractServiceOptions(90, Raw: true, Password: null),
            CancellationToken.None);

        Assert.Equal(2, result.PageCount);
        RecordedProgressStage stage = Assert.Single(output.Stages);
        Assert.Equal("Extracting images", stage.Description);
        Assert.Equal(2, stage.Total);
        Assert.Equal(2, stage.Advances);
        Assert.True(stage.Completed);
    }

    [Fact]
    public async Task ExtractCommandReportsValidationAndCommitStages()
    {
        using var temp = new TemporaryDirectory();
        string input = temp.Combine("in.pdf");
        CreatePdf(input, 1);
        string destination = temp.Combine("images");
        var fake = new FakePdfService
        {
            ExtractHandler = (_, stagingDirectory, _, _) =>
            {
                _ = Directory.CreateDirectory(stagingDirectory);
                string file = Path.Combine(stagingDirectory, "page_1_img_1.jpg");
                WriteJpeg(file, 30, 30);
                return Task.FromResult(new ExtractResult(
                    1,
                    1,
                    [new GeneratedFile(file, "page_1_img_1.jpg")],
                    [],
                    []));
            },
        };
        var output = new FakeCommandOutput();

        int code = await new ExtractCommand(fake, output).ExecuteAsync(
            null!,
            new ExtractSettings { FilePath = input, DestDir = destination, Raw = true },
            CancellationToken.None);

        Assert.Equal(0, code);
        Assert.True(File.Exists(Path.Combine(destination, "page_1_img_1.jpg")));
        Assert.Collection(
            output.Stages,
            stage =>
            {
                Assert.Equal("Validating images", stage.Description);
                Assert.Equal(1, stage.Total);
                Assert.Equal(1, stage.Advances);
                Assert.True(stage.Completed);
            },
            stage =>
            {
                Assert.Equal("Committing", stage.Description);
                Assert.Equal(1, stage.Total);
                Assert.Equal(1, stage.Advances);
                Assert.True(stage.Completed);
            });
    }

    private static void CreatePdf(string path, int pageCount)
    {
        using var writer = new PdfWriter(path);
        using var document = new PdfDocument(writer);
        for (int i = 0; i < pageCount; i++)
        {
            PdfPage page = document.AddNewPage(new PageSize(612, 792));
            page.SetRotation(0);
        }
    }

    private static void WriteJpeg(string path, int width, int height)
    {
        using var image = new Image<Rgba32>(width, height, new Rgba32(100, 120, 140));
        image.Save(path, new JpegEncoder { Quality = 90 });
    }

    private sealed class RecordingProgressUi : IProgressUi
    {
        public int RunCalls { get; private set; }
        public bool IsEnabled => true;

        public Task<T> RunAsync<T>(string description, long? total, Func<IProgressHandle, Task<T>> operation)
        {
            RunCalls++;
            return operation(NullProgressHandle.Instance);
        }
    }
}
