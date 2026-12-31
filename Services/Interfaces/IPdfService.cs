using RanaPdfTool.Models;

namespace RanaPdfTool.Services.Interfaces;

public interface IPdfService
{
    Task<MergeResult> MergeImagesToPdfAsync(
        DirectoryNode rootNode,
        string outputPdfPath,
        string temporaryDirectory,
        MergeServiceOptions options,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ResizeResult> ResizePdfPagesAsync(
        string inputPdfPath,
        string outputPdfPath,
        string? password,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    Task<ExtractResult> ExtractImagesAsync(
        string inputPdfPath,
        string stagingDirectory,
        ExtractServiceOptions options,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
