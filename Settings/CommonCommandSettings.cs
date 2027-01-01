using System.ComponentModel;

using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaPdfTool.Settings;

public abstract class CommonCommandSettings : CommandSettings
{
    [CommandOption("--verbose")]
    [Description("Default: off. Print per-item diagnostics to stderr and disable dynamic progress; unexpected exceptions include a stack trace. Cannot be used with '--quiet'.")]
    public bool Verbose { get; set; }

    [CommandOption("--quiet")]
    [Description("Default: off. Suppress INFO, SUCCESS, dynamic progress and WARNING output. Errors, failure lists, partial-success and cancellation messages are still printed. Cannot be used with '--verbose'.")]
    public bool Quiet { get; set; }

    public override ValidationResult Validate()
        => (Verbose, Quiet) switch
        {
            (true, true) => ValidationResult.Error("The '--verbose' option cannot be used with '--quiet'."),
            _ => ValidationResult.Success()
        };

    protected static ValidationResult FirstError(params ValidationResult[] results)
    {
        foreach (ValidationResult result in results)
        {
            if (result is not { Successful: true })
                return result;
        }
        return ValidationResult.Success();
    }
}
