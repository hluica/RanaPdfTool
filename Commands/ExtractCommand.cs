using RanaPdfTool.Errors;
using RanaPdfTool.Models;
using RanaPdfTool.Output;
using RanaPdfTool.Services.Interfaces;
using RanaPdfTool.Settings;
using RanaPdfTool.Utils;

using Spectre.Console.Cli;

namespace RanaPdfTool.Commands;

public sealed class ExtractCommand(IPdfService pdfService, ICommandOutput output) : AsyncCommand<ExtractSettings>
{
    private readonly IPdfService _pdfService = pdfService;
    private readonly ICommandOutput _output = output;

    public override async Task<int> ExecuteAsync(CommandContext context, ExtractSettings settings, CancellationToken cancellationToken)
    {
        _output.Configure(settings.Verbose, settings.Quiet);
        OutputTransaction? transaction = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(settings.FilePath))
                throw new UsageException("Option '--file' is required.");

            string inputFile = ResolveInputPath(settings.FilePath);
            if (!File.Exists(inputFile) || !Path.GetExtension(inputFile).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                throw new OperationException($"Invalid PDF file: {inputFile}");

            string baseOutputDirectory = ResolveOutputBaseDirectory(settings, inputFile);
            string finalOutputDirectory = settings.CreateSubFolder
                ? Path.Combine(baseOutputDirectory, Path.GetFileNameWithoutExtension(inputFile))
                : baseOutputDirectory;
            if (PathHelper.EntryExists(finalOutputDirectory) && !Directory.Exists(finalOutputDirectory))
                throw new OperationException($"Output path exists and is not a directory: {finalOutputDirectory}");

            _output.Info("Extracting images from PDF...");
            transaction = OutputTransaction.ForDirectoryTarget(finalOutputDirectory);
            var options = new ExtractServiceOptions(settings.Quality ?? 90, settings.Raw, settings.Password);

            ExtractResult result = await _pdfService.ExtractImagesAsync(
                inputFile,
                transaction.StagingRoot,
                options,
                cancellationToken);

            foreach (string warning in result.Warnings)
                _output.Warning(warning);

            var failures = new List<ProcessingFailure>(result.Failures);
            List<PendingOutput> pending = result.Files.Count == 0
                ? []
                : await _output.RunStageAsync(
                    "Validating images",
                    result.Files.Count,
                    handle => Task.Run(() =>
                    {
                        var validated = new List<PendingOutput>();
                        foreach (GeneratedFile file in result.Files)
                        {
                            string finalPath = Path.Combine(finalOutputDirectory, file.FileName);
                            try
                            {
                                OutputValidator.ValidateImage(file.StagedPath);
                                validated.Add(new PendingOutput(file.StagedPath, finalPath));
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                failures.Add(new ProcessingFailure(finalPath, ex.Message));
                            }

                            handle.Advance();
                        }

                        return validated;
                    }));

            _output.Info($"Scanned {result.PageCount} page(s), selected {result.ExtractedCount} image(s), failed {failures.Count} item(s).");

            if (pending.Count == 0)
            {
                ReportFailures(failures);
                _output.Warning(failures.Count > 0
                    ? "All candidate images failed; no image files were created."
                    : "No extractable images were found; no image files were created.");
                return 0;
            }

            ConflictMode mode = ParseConflictMode(settings.OnConflict);
            IReadOnlyList<string> committed = await _output.RunStageAsync(
                "Committing",
                pending.Count,
                handle => Task.Run(() => transaction.Commit(
                    pending,
                    mode,
                    cancellationToken,
                    _ => handle.Advance())));

            if (failures.Count == 0)
            {
                for (int i = 0; i < committed.Count; i++)
                    _output.Success($"Extracted image {i + 1}/{committed.Count}:", committed[i]);
                return 0;
            }

            _output.Partial(
                $"Extracted {committed.Count} image(s) despite {failures.Count} failure(s).",
                committed);
            ReportFailures(failures);
            return 1;
        }
        catch (OperationCanceledException)
        {
            _output.Cancelled("Operation cancelled. No final output was changed.");
            return 130;
        }
        catch (UsageException ex)
        {
            _output.Error(ErrorClassifier.Describe(ex));
            return 2;
        }
        catch (Exception ex)
        {
            _output.Error(ErrorClassifier.Describe(ex));
            if (_output.IsVerbose && ErrorClassifier.IsUnexpected(ex))
                _output.WriteException(ex);
            return 1;
        }
        finally
        {
            if (transaction != null)
            {
                transaction.Dispose();
                if (transaction.CleanupWarning != null)
                    _output.Warning(transaction.CleanupWarning);
            }
        }
    }

    private static string ResolveInputPath(string path)
    {
        try
        {
            return PathHelper.ResolveAbsolutePath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new OperationException($"Invalid file path: {path}", ex);
        }
    }

    private static string ResolveOutputBaseDirectory(ExtractSettings settings, string inputFile)
    {
        string directory;
        if (!string.IsNullOrEmpty(settings.DestDir))
        {
            try
            {
                directory = PathHelper.ResolveAbsolutePath(settings.DestDir);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                throw new OperationException($"Invalid destination path: {settings.DestDir}", ex);
            }

            if (PathHelper.EntryExists(directory) && !Directory.Exists(directory))
                throw new OperationException($"Destination path exists and is not a directory: {directory}");
            return directory;
        }

        return Path.GetDirectoryName(inputFile)!;
    }

    private static ConflictMode ParseConflictMode(string? value)
        => value switch
        {
            "rename" => ConflictMode.Rename,
            "overwrite" => ConflictMode.Overwrite,
            _ => ConflictMode.Fail
        };

    private void ReportFailures(IReadOnlyList<ProcessingFailure> failures)
    {
        foreach (ProcessingFailure failure in failures)
            _output.Failure(failure.SourcePath, failure.Message, failure.PageNumber, failure.ImageNumber);
    }
}
