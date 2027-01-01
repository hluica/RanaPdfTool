namespace RanaPdfTool.Output;

/// <summary>UI-only progress abstraction; never participates in business results.</summary>
public interface IProgressHandle
{
    void Advance(long amount = 1);
}

/// <summary>Runs one terminal progress stage around an operation.</summary>
public interface IProgressUi
{
    bool IsEnabled { get; }

    Task<T> RunAsync<T>(string description, long? total, Func<IProgressHandle, Task<T>> operation);
}

public sealed class NullProgressHandle : IProgressHandle
{
    public static NullProgressHandle Instance { get; } = new();

    private NullProgressHandle()
    {
    }

    public void Advance(long amount = 1)
    {
    }
}

public sealed class NullProgressUi : IProgressUi
{
    public static NullProgressUi Instance { get; } = new();

    private NullProgressUi()
    {
    }

    public bool IsEnabled => false;

    public Task<T> RunAsync<T>(string description, long? total, Func<IProgressHandle, Task<T>> operation)
        => operation(NullProgressHandle.Instance);
}

public static class ProgressUiExtensions
{
    public static Task<T> RunStageAsync<T>(
        this IProgressUi? progress,
        bool enabled,
        string description,
        long? total,
        Func<IProgressHandle, Task<T>> operation)
    {
        if (!enabled
            || progress is null
            || !progress.IsEnabled
            || (total is long count && count <= 0))
        {
            return operation(NullProgressHandle.Instance);
        }

        return progress.RunAsync(description, total, operation);
    }
}
