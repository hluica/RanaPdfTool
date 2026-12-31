namespace RanaPdfTool.Models;

public sealed record MergeServiceOptions(
    bool Raw,
    bool Resize,
    int Quality,
    int? Dpi,
    int MemoryBudgetMiB);

public sealed record ExtractServiceOptions(
    int Quality,
    bool Raw,
    string? Password);
