namespace RanaPdfTool.Output;

public interface ICommandOutput
{
    bool IsVerbose { get; }
    bool IsQuiet { get; }

    void Configure(bool verbose, bool quiet);
    void Info(string text);
    void Success(string message, string committedPath);
    void Warning(string text);
    void Error(string text);
    void Partial(string message, IReadOnlyList<string> committedPaths);
    void Cancelled(string text);
    void Verbose(string text);
    void Failure(string sourcePath, string message, int? pageNumber = null, int? imageNumber = null);
    void WriteException(Exception exception);
    Task<T> RunStageAsync<T>(string description, long? total, Func<IProgressHandle, Task<T>> operation);
}
