using System.ComponentModel;

using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaPdfTool.Settings;

public sealed class ExtractSettings : CommonCommandSettings
{
    [CommandOption("-f|--file <FILE>", isRequired: true)]
    [Description("Existing PDF file to extract images from. Required.")]
    public string? FilePath { get; set; }

    [CommandOption("-d|--destination <PATH>")]
    [Description("Output directory. Defaults to the directory containing the input PDF. Created only when at least one image is produced.")]
    public string? DestDir { get; set; }

    [CommandOption("--subfolder")]
    [Description("Default: off. Write into <destination>/<input file name without extension>.")]
    public bool CreateSubFolder { get; set; }

    [CommandOption("-q|--quality <NUMBER>")]
    [Description("JPEG quality for re-encoded images, 1-100 (default: 90). Cannot be used explicitly with '--raw'.")]
    public int? Quality { get; set; }

    [CommandOption("--raw")]
    [Description("Default: off. Keep original bytes/formats when safe. Alpha masks or non-identity /Decode produce PNG. Cannot be used explicitly with '--quality'.")]
    public bool Raw { get; set; }

    [CommandOption("-p|--password <PASSWORD>")]
    [Description("User or owner password for an encrypted PDF. The tool does not enforce PDF permission bits.")]
    public string? Password { get; set; }

    [CommandOption("--on-conflict <MODE>")]
    [Description("Existing output handling for each image: fail (default), rename, or overwrite. Values are lowercase and case-sensitive.")]
    public string? OnConflict { get; set; }

    public override ValidationResult Validate()
    {
        if (string.IsNullOrWhiteSpace(FilePath))
            return ValidationResult.Error("Option '--file' is required.");

        return FirstError(
            base.Validate(),
            (Raw, Quality) switch
            {
                (true, not null) => ValidationResult.Error("The '--quality' option cannot be used with '--raw'."),
                (_, < 1 or > 100) => ValidationResult.Error("Quality must be between 1 and 100."),
                _ => ValidationResult.Success()
            },
            Password is { Length: 0 } ? ValidationResult.Error("Password must not be empty.") : ValidationResult.Success(),
            SettingsValidation.ValidateConflict(OnConflict));
    }
}
