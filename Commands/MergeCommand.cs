using NaturalSort.Extension;

using RanaPdfTool.Errors;
using RanaPdfTool.Models;
using RanaPdfTool.Output;
using RanaPdfTool.Services.Interfaces;
using RanaPdfTool.Settings;
using RanaPdfTool.Utils;

using Spectre.Console.Cli;

namespace RanaPdfTool.Commands;

public sealed class MergeCommand(IPdfService pdfService, ICommandOutput output) : AsyncCommand<MergeSettings>
{
    private readonly IPdfService _pdfService = pdfService;
    private readonly ICommandOutput _output = output;

    public override async Task<int> ExecuteAsync(CommandContext context, MergeSettings settings, CancellationToken cancellationToken)
    {
        _output.Configure(settings.Verbose, settings.Quiet);

        OutputTransaction? transaction = null;
        PrivateTempDirectory? tempDirectory = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(settings.SourceDir))
                throw new UsageException("Option '--source' is required.");
            if (string.IsNullOrWhiteSpace(settings.DestDir))
                throw new UsageException("Option '--destination' is required.");

            string sourceDirectory = ResolvePath(settings.SourceDir, "source");
            if (!Directory.Exists(sourceDirectory))
                throw new OperationException($"Source directory not found: {sourceDirectory}");

            string rawDestination = ResolvePath(settings.DestDir, "destination");
            bool explicitPdf = rawDestination.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            string finalPdfPath;
            if (explicitPdf)
            {
                finalPdfPath = rawDestination;
            }
            else
            {
                if (Path.HasExtension(rawDestination))
                {
                    _output.Warning($"Destination extension '{Path.GetExtension(rawDestination)}' is not .pdf; treating the path as a directory.");
                }
                if (PathHelper.EntryExists(rawDestination) && !Directory.Exists(rawDestination))
                    throw new OperationException($"Destination path exists and is not a directory: {rawDestination}");

                string sourceName = GetSourceName(sourceDirectory);
                finalPdfPath = Path.Combine(rawDestination, $"{sourceName}.pdf");
            }

            var comparer = StringComparer.OrdinalIgnoreCase.WithNaturalSort();
            _output.Info("Scanning source directory...");
            DirectoryScanResult scan = await _output.RunStageAsync(
                "Scanning",
                null,
                _ => Task.Run(
                    () => NodeHelper.BuildDirectoryTree(new DirectoryInfo(sourceDirectory), comparer, cancellationToken),
                    cancellationToken));
            foreach (string warning in scan.Warnings)
                _output.Warning(warning);

            int totalFiles = scan.Root.TotalFileCount();
            _output.Info($"Found {totalFiles} candidate image(s) and {scan.Failures.Count} scan failure(s).");

            if (totalFiles == 0)
            {
                ReportFailures(scan.Failures);
                _output.Warning(scan.Failures.Count > 0
                    ? "No usable images were found; no PDF was created."
                    : "No images found in source directory; no PDF was created.");
                return 0;
            }

            transaction = OutputTransaction.ForFileTarget(finalPdfPath);
            tempDirectory = PrivateTempDirectory.Create();
            string stagedPdf = transaction.GetStagedPath("output.pdf");
            var options = new MergeServiceOptions(
                settings.Raw,
                settings.Resize,
                settings.Quality ?? 90,
                settings.Dpi,
                settings.MemoryBudget ?? 1024);

            MergeResult result = await _pdfService.MergeImagesToPdfAsync(
                scan.Root,
                stagedPdf,
                tempDirectory.Path,
                options,
                cancellationToken);

            var failures = new List<ProcessingFailure>(scan.Failures);
            failures.AddRange(result.Failures);
            foreach (string warning in result.Warnings)
                _output.Warning(warning);

            _output.Info($"Processed {result.CandidateCount} candidate image(s), generated {result.PageCount} page(s), with {failures.Count} failure(s).");

            if (result.PageCount == 0)
            {
                ReportFailures(failures);
                _output.Warning(failures.Count > 0
                    ? "All candidate images failed; no PDF was created."
                    : "No valid images were found; no PDF was created.");
                return 0;
            }

            OutputValidator.ValidatePdf(stagedPdf);
            ConflictMode mode = ParseConflictMode(settings.OnConflict);
            IReadOnlyList<string> committed = transaction.Commit(
                [new PendingOutput(stagedPdf, finalPdfPath)],
                mode,
                cancellationToken);

            if (failures.Count == 0)
            {
                _output.Success("Successfully created:", committed[0]);
                return 0;
            }

            _output.Partial(
                $"PDF created with {result.PageCount} page(s) despite {failures.Count} failure(s).",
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
            if (tempDirectory != null)
            {
                tempDirectory.Dispose();
                if (tempDirectory.CleanupWarning != null)
                    _output.Warning(tempDirectory.CleanupWarning);
            }
            if (transaction != null)
            {
                transaction.Dispose();
                if (transaction.CleanupWarning != null)
                    _output.Warning(transaction.CleanupWarning);
            }
        }
    }

    private static string ResolvePath(string path, string label)
    {
        try
        {
            return PathHelper.ResolveAbsolutePath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new OperationException($"Invalid {label} path: {path}", ex);
        }
    }

    private static string GetSourceName(string sourceDirectory)
    {
        var info = new DirectoryInfo(sourceDirectory);
        string name = info.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = info.Root.Name
                .Replace(Path.VolumeSeparatorChar.ToString(), string.Empty)
                .Replace(Path.DirectorySeparatorChar.ToString(), string.Empty);
        }
        return string.IsNullOrWhiteSpace(name) ? "output" : name;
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
