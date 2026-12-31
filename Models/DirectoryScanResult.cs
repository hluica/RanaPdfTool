namespace RanaPdfTool.Models;

public sealed record DirectoryScanResult(
    DirectoryNode Root,
    IReadOnlyList<ProcessingFailure> Failures,
    IReadOnlyList<string> Warnings);
