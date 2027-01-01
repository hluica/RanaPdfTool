using RanaPdfTool.Models;

namespace RanaPdfTool.Services.Interfaces;

public interface IPdfService
{
    Task<MergeResult> MergeImagesToPdfAsync(
        DirectoryNode rootNode,
        string outputPdfPath,
        string temporaryDirectory,
        MergeServiceOptions options,
        CancellationToken cancellationToken = default);

    Task<ResizeResult> ResizePdfPagesAsync(
        string inputPdfPath,
        string outputPdfPath,
        string? password,
        CancellationToken cancellationToken = default);

    Task<ExtractResult> ExtractImagesAsync(
        string inputPdfPath,
        string stagingDirectory,
        ExtractServiceOptions options,
        CancellationToken cancellationToken = default);
}
