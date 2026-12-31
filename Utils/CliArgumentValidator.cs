using RanaPdfTool.Errors;

namespace RanaPdfTool.Utils;

/// <summary>Enforces case-sensitive commands/options before Spectre's case-insensitive parser runs.</summary>
public static class CliArgumentValidator
{
    private static readonly string[] Commands = ["merge", "extract", "resize"];
    private static readonly HashSet<string> GlobalOptions = ["-h", "--help", "-v", "--version"];

    private static readonly IReadOnlyDictionary<string, HashSet<string>> CommandOptions =
        new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            ["merge"] = new HashSet<string>(StringComparer.Ordinal)
            {
                "-s", "--source", "-d", "--destination", "-q", "--quality", "--raw", "-r", "--resize",
                "--dpi", "--on-conflict", "--memory-budget", "--verbose", "--quiet", "-h", "--help"
            },
            ["extract"] = new HashSet<string>(StringComparer.Ordinal)
            {
                "-f", "--file", "-d", "--destination", "--subfolder", "-q", "--quality", "--raw",
                "-p", "--password", "--on-conflict", "--verbose", "--quiet", "-h", "--help"
            },
            ["resize"] = new HashSet<string>(StringComparer.Ordinal)
            {
                "-f", "--file", "-s", "--suffix", "-o", "--overwrite", "--on-conflict",
                "-p", "--password", "--verbose", "--quiet", "-h", "--help"
            }
        };

    public static void Validate(string[] args)
    {
        if (args.Length == 0)
            return;

        string command = args[0];
        if (command.StartsWith('-'))
        {
            foreach (string arg in args)
            {
                string name = OptionName(arg);
                if (!GlobalOptions.Contains(name))
                    throw new UsageException($"Unknown option '{name}'.");
            }
            return;
        }

        if (!Commands.Contains(command, StringComparer.Ordinal))
        {
            string display = PathHelper.SanitizeForDisplay(command);
            throw new UsageException($"Unknown command '{display}'. Commands are case-sensitive.");
        }

        HashSet<string> allowed = CommandOptions[command];
        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith('-') || arg == "-")
                continue;
            string name = OptionName(arg);
            if (!allowed.Contains(name))
                throw new UsageException($"Unknown option '{name}'. Options are case-sensitive.");
        }
    }

    private static string OptionName(string arg)
    {
        int equals = arg.IndexOf('=');
        return equals >= 0 ? arg[..equals] : arg;
    }
}
