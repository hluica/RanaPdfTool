using Spectre.Console;

namespace RanaPdfTool.Output;

/// <summary>Determines whether ANSI colors are allowed for a standard stream.</summary>
public static class ConsoleOutputCapabilities
{
    public static bool ShouldUseColor(bool isRedirected, string? noColor, string? term)
    {
        if (isRedirected)
            return false;
        if (!string.IsNullOrEmpty(noColor))
            return false;
        return !string.Equals(term, "dumb", StringComparison.OrdinalIgnoreCase);
    }

    public static bool DetectForStdout()
        => ShouldUseColor(
            Console.IsOutputRedirected,
            Environment.GetEnvironmentVariable("NO_COLOR"),
            Environment.GetEnvironmentVariable("TERM"));

    public static bool DetectForStderr()
        => ShouldUseColor(
            Console.IsErrorRedirected,
            Environment.GetEnvironmentVariable("NO_COLOR"),
            Environment.GetEnvironmentVariable("TERM"));
}

/// <summary>Creates the injected Spectre.Console standard streams.</summary>
public static class ConsoleOutputFactory
{
    public static IAnsiConsole Create(TextWriter writer, bool useColor, bool interactive, int? width = null)
    {
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = useColor ? AnsiSupport.Yes : AnsiSupport.No,
            ColorSystem = useColor ? ColorSystemSupport.Standard : ColorSystemSupport.NoColors,
            Interactive = interactive ? InteractionSupport.Yes : InteractionSupport.No,
            Out = new AnsiConsoleOutput(writer),
            // Disable default enrichers: CI environment detection must not override explicit capabilities.
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
        });

        if (width.HasValue)
            console.Profile.Width = width.Value;
        return console;
    }

    /// <summary>Creates the transient progress console with an explicit terminal width.</summary>
    public static IAnsiConsole CreateProgress(TextWriter writer, bool useColor, int terminalWidth)
    {
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = useColor ? AnsiSupport.Yes : AnsiSupport.No,
            ColorSystem = useColor ? ColorSystemSupport.Standard : ColorSystemSupport.NoColors,
            Interactive = useColor ? InteractionSupport.Yes : InteractionSupport.No,
            Out = new AnsiConsoleOutput(writer),
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
        });

        console.Profile.Width = terminalWidth > 0 ? terminalWidth : 80;
        return console;
    }
}
