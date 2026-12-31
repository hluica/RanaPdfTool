using System.ComponentModel;

using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaPdfTool.Settings;

public sealed class MergeSettings : CommonCommandSettings
{
    [CommandOption("-s|--source <PATH>", isRequired: true)]
    [Description("Existing source directory containing .jpg, .jpeg and .png images (recursive).")]
    public string? SourceDir { get; set; }

    [CommandOption("-d|--destination <PATH>", isRequired: true)]
    [Description("Output PDF file path (ending in .pdf) or output directory. If a directory, the PDF is named after the source directory.")]
    public string? DestDir { get; set; }

    [CommandOption("-q|--quality <NUMBER>")]
    [Description("JPEG quality for PNG-to-JPEG conversion, 1-100 (default: 90). Cannot be used explicitly with '--raw'.")]
    public int? Quality { get; set; }

    [CommandOption("--raw")]
    [Description("Default: off. Do not convert PNG images to JPEG. JPEG remains JPEG; PNG keeps alpha through a PDF soft mask. Cannot be used explicitly with '--quality'.")]
    public bool Raw { get; set; }

    [CommandOption("-r|--resize")]
    [Description("Default: off. Scale each page to 595.276 pt wide while preserving the oriented image aspect ratio. DPI does not affect ratios.")]
    public bool Resize { get; set; }

    [CommandOption("--dpi <DPI>")]
    [Description("Override the DPI used to size pages, 1-2400. Without it, image metadata is used and invalid or missing metadata falls back to 72.")]
    public int? Dpi { get; set; }

    [CommandOption("--on-conflict <MODE>")]
    [Description("Existing output handling: fail (default), rename, or overwrite. Values are lowercase and case-sensitive.")]
    public string? OnConflict { get; set; }

    [CommandOption("--memory-budget <MIB>")]
    [Description("Memory budget for concurrent image decode/encode, 64-16384 MiB (default: 1024).")]
    public int? MemoryBudget { get; set; }

    public override ValidationResult Validate()
    {
        ValidationResult required = FirstError(
            string.IsNullOrWhiteSpace(SourceDir) ? ValidationResult.Error("Option '--source' is required.") : ValidationResult.Success(),
            string.IsNullOrWhiteSpace(DestDir) ? ValidationResult.Error("Option '--destination' is required.") : ValidationResult.Success());
        if (required is not { Successful: true })
            return required;

        return FirstError(
            base.Validate(),
            (Raw, Quality) switch
            {
                (true, not null) => ValidationResult.Error("The '--quality' option cannot be used with '--raw'."),
                (_, < 1 or > 100) => ValidationResult.Error("Quality must be between 1 and 100."),
                _ => ValidationResult.Success()
            },
            Dpi is < 1 or > 2400 ? ValidationResult.Error("DPI must be between 1 and 2400.") : ValidationResult.Success(),
            MemoryBudget is < 64 or > 16384 ? ValidationResult.Error("Memory budget must be between 64 and 16384 MiB.") : ValidationResult.Success(),
            SettingsValidation.ValidateConflict(OnConflict));
    }
}
