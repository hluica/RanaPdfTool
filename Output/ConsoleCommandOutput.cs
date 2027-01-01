using RanaPdfTool.Utils;

using Spectre.Console;

namespace RanaPdfTool.Output;

public sealed class ConsoleCommandOutput : ICommandOutput
{
    private readonly IAnsiConsole _out;
    private readonly IAnsiConsole _error;
    private readonly IProgressUi _progress;

    public ConsoleCommandOutput(IAnsiConsole output, IAnsiConsole error, IProgressUi? progress = null)
    {
        _out = output;
        _error = error;
        _progress = progress ?? NullProgressUi.Instance;
    }

    public bool IsVerbose { get; private set; }
    public bool IsQuiet { get; private set; }

    public void Configure(bool verbose, bool quiet)
    {
        IsVerbose = verbose;
        IsQuiet = quiet;
    }

    public void Info(string text)
    {
        if (IsQuiet)
            return;
        _out.MarkupLine($"[grey][[INFO]][/] {Safe(text)}");
    }

    public void Success(string message, string committedPath)
    {
        if (IsQuiet)
            return;
        string link = MarkupHelper.FileLinkMarkup(committedPath);
        _out.MarkupLine($"[green][[SUCCESS]][/] {Safe(message)} {link}");
    }

    public void Warning(string text)
    {
        if (IsQuiet)
            return;
        _error.MarkupLine($"[yellow][[WARNING]][/] {Safe(text)}");
    }

    public void Error(string text)
        => _error.MarkupLine($"[red][[ERROR]][/] {Safe(text)}");

    public void Partial(string message, IReadOnlyList<string> committedPaths)
    {
        _error.MarkupLine($"[yellow][[PARTIAL]][/] {Safe(message)}");
        foreach (string path in committedPaths)
        {
            string link = MarkupHelper.FileLinkMarkup(path);
            _error.MarkupLine($"  [yellow][[PARTIAL]][/] {link}");
        }
    }

    public void Cancelled(string text)
        => _error.MarkupLine($"[yellow][[CANCELLED]][/] {Safe(text)}");

    public void Verbose(string text)
    {
        if (!IsVerbose)
            return;
        _error.MarkupLine($"[grey]{Safe(text)}[/]");
    }

    public void Failure(string sourcePath, string message, int? pageNumber = null, int? imageNumber = null)
    {
        string location = pageNumber.HasValue
            ? $"Page {pageNumber.Value}"
            : imageNumber.HasValue
                ? $"Image {imageNumber.Value}"
                : "Item";
        _error.MarkupLine($"[red][[ERROR]][/] {Safe(location)}: {Safe(PathHelper.SanitizeForDisplay(sourcePath))}: {Safe(message)}");
    }

    public void WriteException(Exception exception)
        => _error.WriteException(exception, ExceptionFormats.ShortenEverything);

    public Task<T> RunStageAsync<T>(string description, long? total, Func<IProgressHandle, Task<T>> operation)
        => _progress.RunStageAsync(!IsQuiet && !IsVerbose, description, total, operation);

    private static string Safe(string text)
        => Markup.Escape(PathHelper.SanitizeForDisplay(text));
}
