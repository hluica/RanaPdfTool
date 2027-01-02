using Spectre.Console;
using Spectre.Console.Cli;

namespace RanaPdfTool.Settings;

internal static class SettingsValidation
{
    private static readonly char[] ForbiddenSuffixCharacters = ['/', '\\', '<', '>', ':', '"', '|', '?', '*'];

    public static ValidationResult ValidateConflict(string? value)
        => value is null or "fail" or "rename" or "overwrite"
            ? ValidationResult.Success()
            : ValidationResult.Error("Option '--on-conflict' must be one of: fail, rename, overwrite (lowercase).");

    public static ValidationResult ValidateSuffix(string? suffix) => string.IsNullOrWhiteSpace(suffix) || suffix.Length is < 1 or > 64
            ? ValidationResult.Error("Suffix must contain between 1 and 64 characters and must not be blank.")
            : suffix is "." or ".."
            ? ValidationResult.Error("Suffix must not be '.' or '..'.")
            : suffix.IndexOfAny(ForbiddenSuffixCharacters) >= 0 || suffix.Any(char.IsControl)
            ? ValidationResult.Error("Suffix must not contain path separators, control characters, or any of: < > : \" | ? *")
            : suffix.EndsWith(' ') || suffix.EndsWith('.')
            ? ValidationResult.Error("Suffix must not end with a space or a period.")
            : ValidationResult.Success();
}
