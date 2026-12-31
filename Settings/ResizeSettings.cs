using System.ComponentModel;

using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaPdfTool.Settings;

public sealed class ResizeSettings : CommonCommandSettings
{
    [CommandOption("-f|--file <FILE>", isRequired: true)]
    [Description("Existing PDF file to resize. May be a symbolic link. Required.")]
    public string? FilePath { get; set; }

    [CommandOption("-s|--suffix <STRING>")]
    [Description("Suffix for the new PDF (default: resized). 1-64 characters; no path separators, control characters or < > : \" | ? *; must not end in a space or period.")]
    public string Suffix { get; set; } = "resized";

    [CommandOption("-o|--overwrite")]
    [Description("Default: off. Atomically replace the input PDF's final real target while preserving a symlink. Cannot be used with '--on-conflict'.")]
    public bool Overwrite { get; set; }

    [CommandOption("--on-conflict <MODE>")]
    [Description("Existing output handling without --overwrite: fail (default), rename, or overwrite. Values are lowercase and case-sensitive. Cannot be used with '--overwrite'.")]
    public string? OnConflict { get; set; }

    [CommandOption("-p|--password <PASSWORD>")]
    [Description("User or owner password for an encrypted PDF. The tool does not enforce PDF permission bits.")]
    public string? Password { get; set; }

    public override ValidationResult Validate()
    {
        if (string.IsNullOrWhiteSpace(FilePath))
            return ValidationResult.Error("Option '--file' is required.");

        return FirstError(
            base.Validate(),
            Overwrite && OnConflict is not null
                ? ValidationResult.Error("The '--overwrite' option cannot be used with '--on-conflict'.")
                : ValidationResult.Success(),
            SettingsValidation.ValidateSuffix(Suffix),
            Password is { Length: 0 } ? ValidationResult.Error("Password must not be empty.") : ValidationResult.Success(),
            SettingsValidation.ValidateConflict(OnConflict));
    }
}
