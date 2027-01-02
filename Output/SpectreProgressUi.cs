using System.Runtime.ExceptionServices;

using Spectre.Console;

namespace RanaPdfTool.Output;

/// <summary>Creates a progress UI only for an interactive, color-capable stdout.</summary>
public static class ProgressUiFactory
{
    public static IProgressUi CreateForStdout(
        TextWriter writer,
        bool isTerminal,
        bool useColor,
        int terminalWidth)
    {
        if (!isTerminal || !useColor)
            return NullProgressUi.Instance;

        var console = ConsoleOutputFactory.CreateProgress(writer, useColor, terminalWidth);
        return new SpectreProgressUi(console);
    }
}

/// <summary>Spectre.Console stage progress using an injected output and standard 16-color styles.</summary>
public sealed class SpectreProgressUi(IAnsiConsole console) : IProgressUi
{
    private static readonly Style ProcessingStyle = new(foreground: Color.Yellow);
    private static readonly Style FinishedStyle = new(foreground: Color.Green);
    private static readonly Style RemainingStyle = new(foreground: Color.Grey);

    private readonly IAnsiConsole _console = console ?? throw new ArgumentNullException(nameof(console));

    public bool IsEnabled { get; } = console.Profile.Capabilities.Interactive && console.Profile.Capabilities.Ansi;

    public async Task<T> RunAsync<T>(
        string description,
        long? total,
        Func<IProgressHandle, Task<T>> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (!IsEnabled || (total is long count && count <= 0))
            return await operation(NullProgressHandle.Instance).ConfigureAwait(false);

        T result = default!;
        ExceptionDispatchInfo? operationFailure = null;
        Task<T>? operationTask = null;
        bool operationStarted = false;

        var progress = CreateProgress(total);
        try
        {
            await progress.StartAsync(async context =>
            {
                var task = context.AddTask(
                    Markup.Escape(description),
                    autoStart: true,
                    maxValue: total ?? 100);
                if (total is null)
                    task.IsIndeterminate = true;

                var handle = new SpectreProgressHandle(task);
                try
                {
                    operationStarted = true;
                    operationTask = operation(handle);
                    result = await operationTask.ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    operationFailure = ExceptionDispatchInfo.Capture(ex);
                    throw;
                }
                finally
                {
                    try
                    {
                        task.StopTask();
                    }
                    catch { }
                }
            }).ConfigureAwait(false);

            operationFailure?.Throw();
            return result;
        }
        catch (Exception)
        {
            operationFailure?.Throw();

            if (operationStarted && operationTask is not null)
            {
                try
                {
                    return await operationTask.ConfigureAwait(false);
                }
                catch (Exception operationException)
                {
                    ExceptionDispatchInfo.Capture(operationException).Throw();
                    throw;
                }
            }

            // The callback never started: UI failure must not prevent the stage from running.
            return await operation(NullProgressHandle.Instance).ConfigureAwait(false);
        }
    }

    private Progress CreateProgress(long? total)
    {
        var bar = new ProgressBarColumn
        {
            CompletedStyle = ProcessingStyle,
            FinishedStyle = FinishedStyle,
            RemainingStyle = RemainingStyle,
            IndeterminateStyle = ProcessingStyle,
        };

        return total is null
            ? _console.Progress()
                .AutoClear(true)
                .Columns(
                    new TaskDescriptionColumn(),
                    bar,
                    new SpinnerColumn { Style = ProcessingStyle })
            : _console.Progress()
            .AutoClear(true)
            .Columns(
                new TaskDescriptionColumn(),
                bar,
                new PercentageColumn
                {
                    Style = RemainingStyle,
                    CompletedStyle = FinishedStyle,
                },
                new SpinnerColumn
                {
                    Style = ProcessingStyle,
                    CompletedStyle = FinishedStyle,
                },
                new RemainingTimeColumn { Style = RemainingStyle });
    }

    private sealed class SpectreProgressHandle(ProgressTask task) : IProgressHandle
    {
        private readonly object _gate = new();

        public void Advance(long amount = 1)
        {
            if (amount <= 0)
                return;

            lock (_gate)
            {
                try
                {
                    task.Increment(amount);
                }
                catch { }
            }
        }
    }
}
