using RanaPdfTool.Errors;
using RanaPdfTool.Models;
using RanaPdfTool.Output;
using RanaPdfTool.Services.Interfaces;

namespace RanaPdfTool.Services;

/// <summary>Converts PNGs to temporary JPEGs under a byte budget. Order is preserved by input index.</summary>
public sealed class MergeImagePreparer(IImageService imageService, ICommandOutput output)
{
    private readonly IImageService _imageService = imageService;
    private readonly ICommandOutput _output = output;

    public async Task<PreparedImageBatch> PrepareAsync(
        IReadOnlyList<string> paths,
        string temporaryDirectory,
        MergeServiceOptions options,
        IProgressHandle? progress,
        CancellationToken cancellationToken)
    {
        var items = new PreparedImage?[paths.Count];
        var failures = new ProcessingFailure?[paths.Count];
        var budget = new MemoryBudget(checked((long)options.MemoryBudgetMiB * 1024L * 1024L));
        int parallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 4);

        await Parallel.ForEachAsync(
            Enumerable.Range(0, paths.Count),
            new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                string path = paths[index];
                _output.Verbose($"{path}: start");
                try
                {
                    ImageMetadata metadata = _imageService.InspectImage(path);
                    bool isPng = Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase);

                    if (isPng && !options.Raw)
                    {
                        IDisposable lease = await budget.AcquireAsync(metadata.BilledBytes, token).ConfigureAwait(false);
                        string tempPath = Path.Combine(temporaryDirectory, $"{Guid.NewGuid():N}.jpg");
                        try
                        {
                            using (FileStream stream = PrivateFiles.CreateNew(tempPath))
                                _imageService.ConvertPngToJpeg(path, stream, options.Quality);
                            items[index] = new PreparedImage(path, tempPath, metadata, ConvertedToJpeg: true, PlacementOrientation: 1);
                        }
                        catch
                        {
                            TryDelete(tempPath);
                            throw;
                        }
                        finally
                        {
                            lease.Dispose();
                        }
                    }
                    else
                    {
                        items[index] = new PreparedImage(path, path, metadata, ConvertedToJpeg: false, metadata.Orientation);
                    }

                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failures[index] = new ProcessingFailure(path, ex.Message);
                    _output.Verbose($"{path}: failed");
                }
                finally
                {
                    if (!token.IsCancellationRequested)
                        progress?.Advance();
                }
            });

        return new PreparedImageBatch(items, failures.Where(f => f != null).Cast<ProcessingFailure>().ToArray());
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}
