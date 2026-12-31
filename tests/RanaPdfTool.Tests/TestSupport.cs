using System.Diagnostics;

using RanaPdfTool.Models;
using RanaPdfTool.Output;
using RanaPdfTool.Services.Interfaces;

namespace RanaPdfTool.Tests;

public sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ranapdf-tests", Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(Path);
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

public sealed class CliResult(int exitCode, string standardOutput, string standardError)
{
    public int ExitCode { get; } = exitCode;
    public string Stdout { get; } = standardOutput;
    public string Stderr { get; } = standardError;
}

public static class CliRunner
{
    public static async Task<CliResult> RunAsync(string workingDirectory, params string[] args)
    {
        string assembly = System.IO.Path.Combine(AppContext.BaseDirectory, "RanaPdfTool.dll");
        Assert.True(File.Exists(assembly), $"Missing CLI assembly at {assembly}");
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(assembly);
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["NO_COLOR"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start dotnet.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"CLI timed out: {string.Join(' ', args)}");
        }
        return new CliResult(process.ExitCode, await stdout, await stderr);
    }
}

public sealed class FakeCommandOutput : ICommandOutput
{
    public List<string> Infos { get; } = [];
    public List<string> Successes { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<string> Errors { get; } = [];
    public List<string> Cancellations { get; } = [];
    public List<string> VerboseMessages { get; } = [];
    public List<string> Partials { get; } = [];
    public List<string> Failures { get; } = [];
    public bool IsVerbose { get; private set; }
    public bool IsQuiet { get; private set; }

    public void Configure(bool verbose, bool quiet)
    {
        IsVerbose = verbose;
        IsQuiet = quiet;
    }

    public void Info(string text) { if (!IsQuiet) Infos.Add(text); }
    public void Success(string message, string committedPath) { if (!IsQuiet) Successes.Add(message + " " + committedPath); }
    public void Warning(string text) { if (!IsQuiet) Warnings.Add(text); }
    public void Error(string text) => Errors.Add(text);
    public void Partial(string message, IReadOnlyList<string> committedPaths) => Partials.Add(message + " " + string.Join('|', committedPaths));
    public void Cancelled(string text) => Cancellations.Add(text);
    public void Verbose(string text) { if (IsVerbose) VerboseMessages.Add(text); }
    public void Failure(string sourcePath, string message, int? pageNumber = null, int? imageNumber = null) => Failures.Add($"{sourcePath}: {message}");
    public void WriteException(Exception exception) => Errors.Add(exception.ToString());
}

public sealed class FakePdfService : IPdfService
{
    public Func<DirectoryNode, string, string, MergeServiceOptions, IProgress<int>?, CancellationToken, Task<MergeResult>>? MergeHandler { get; set; }
    public Func<string, string, string?, IProgress<double>?, CancellationToken, Task<ResizeResult>>? ResizeHandler { get; set; }
    public Func<string, string, ExtractServiceOptions, IProgress<double>?, CancellationToken, Task<ExtractResult>>? ExtractHandler { get; set; }

    public Task<MergeResult> MergeImagesToPdfAsync(DirectoryNode rootNode, string outputPdfPath, string temporaryDirectory, MergeServiceOptions options, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        => MergeHandler?.Invoke(rootNode, outputPdfPath, temporaryDirectory, options, progress, cancellationToken)
            ?? Task.FromResult(new MergeResult(0, 0, [], []));

    public Task<ResizeResult> ResizePdfPagesAsync(string inputPdfPath, string outputPdfPath, string? password, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        => ResizeHandler?.Invoke(inputPdfPath, outputPdfPath, password, progress, cancellationToken)
            ?? Task.FromResult(new ResizeResult(0, 0, 0, []));

    public Task<ExtractResult> ExtractImagesAsync(string inputPdfPath, string stagingDirectory, ExtractServiceOptions options, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        => ExtractHandler?.Invoke(inputPdfPath, stagingDirectory, options, progress, cancellationToken)
            ?? Task.FromResult(new ExtractResult(0, 0, [], [], []));
}
