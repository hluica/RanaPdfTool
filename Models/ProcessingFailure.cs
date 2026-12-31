namespace RanaPdfTool.Models;

/// <summary>Represents one failed input or page. <see cref="SourcePath"/> is always the user-facing path.</summary>
public sealed record ProcessingFailure(
    string SourcePath,
    string Message,
    int? PageNumber = null,
    int? ImageNumber = null);

public sealed record GeneratedFile(string StagedPath, string FileName);

public sealed record MergeResult(
    int PageCount,
    int CandidateCount,
    IReadOnlyList<ProcessingFailure> Failures,
    IReadOnlyList<string> Warnings);

public sealed record ResizeResult(
    int InputPageCount,
    int ValidPageCount,
    int OutputPageCount,
    IReadOnlyList<ProcessingFailure> Failures);

public sealed record ExtractResult(
    int PageCount,
    int ExtractedCount,
    IReadOnlyList<GeneratedFile> Files,
    IReadOnlyList<ProcessingFailure> Failures,
    IReadOnlyList<string> Warnings);
