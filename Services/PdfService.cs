using RanaPdfTool.Models;
using RanaPdfTool.Output;
using RanaPdfTool.Services.Interfaces;
using RanaPdfTool.Utils;

namespace RanaPdfTool.Services;

public sealed class PdfService(
    MergeImagePreparer imagePreparer,
    ResizePdfService resizeService,
    PdfImageExtractor imageExtractor,
    ICommandOutput output) : IPdfService
{
    private readonly MergeImagePreparer _imagePreparer = imagePreparer;
    private readonly ResizePdfService _resizeService = resizeService;
    private readonly PdfImageExtractor _imageExtractor = imageExtractor;
    private readonly ICommandOutput _output = output;

    public async Task<MergeResult> MergeImagesToPdfAsync(
        DirectoryNode rootNode,
        string outputPdfPath,
        string temporaryDirectory,
        MergeServiceOptions options,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var paths = NodeHelper.GetAllFileLists(rootNode).SelectMany(list => list).ToList();
        if (paths.Count == 0)
            return new MergeResult(0, 0, [], []);

        PreparedImageBatch batch = await _imagePreparer.PrepareAsync(paths, temporaryDirectory, options, cancellationToken);
        var composer = new PdfBookComposer(_output);
        return composer.Compose(rootNode, batch, outputPdfPath, options, progress, cancellationToken);
    }

    public Task<ResizeResult> ResizePdfPagesAsync(
        string inputPdfPath,
        string outputPdfPath,
        string? password,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
        => _resizeService.ResizeAsync(inputPdfPath, outputPdfPath, password, progress, cancellationToken);

    public Task<ExtractResult> ExtractImagesAsync(
        string inputPdfPath,
        string stagingDirectory,
        ExtractServiceOptions options,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
        => _imageExtractor.ExtractAsync(inputPdfPath, stagingDirectory, options, progress, cancellationToken);
}
