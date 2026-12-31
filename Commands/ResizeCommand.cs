using RanaPdfTool.Errors;
using RanaPdfTool.Models;
using RanaPdfTool.Output;
using RanaPdfTool.Services.Interfaces;
using RanaPdfTool.Settings;
using RanaPdfTool.Utils;

using Spectre.Console.Cli;

namespace RanaPdfTool.Commands;

public sealed class ResizeCommand(IPdfService pdfService, ICommandOutput output) : AsyncCommand<ResizeSettings>
{
    private readonly IPdfService _pdfService = pdfService;
    private readonly ICommandOutput _output = output;

    public override async Task<int> ExecuteAsync(CommandContext context, ResizeSettings settings, CancellationToken cancellationToken)
    {
        _output.Configure(settings.Verbose, settings.Quiet);
        OutputTransaction? transaction = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(settings.FilePath))
                throw new UsageException("Option '--file' is required.");

            string inputFile = ResolvePath(settings.FilePath);
            if (!File.Exists(inputFile) || !Path.GetExtension(inputFile).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                throw new OperationException($"Invalid PDF file: {inputFile}");

            string finalPath;
            ConflictMode mode;
            if (settings.Overwrite)
            {
                try
                {
                    finalPath = PathHelper.ResolveFinalTarget(inputFile);
                }
                catch (Exception ex) when (ex is ArgumentException or IOException)
                {
                    throw new OperationException($"Unable to resolve the input PDF target: {inputFile}", ex);
                }
                mode = ConflictMode.Overwrite;
            }
            else
            {
                string directory = Path.GetDirectoryName(inputFile)!;
                string name = Path.GetFileNameWithoutExtension(inputFile);
                finalPath = Path.Combine(directory, $"{name}_{settings.Suffix}.pdf");
                mode = ParseConflictMode(settings.OnConflict);
            }

            _output.Info("Resizing PDF pages...");
            transaction = OutputTransaction.ForFileTarget(finalPath);
            string stagedPdf = transaction.GetStagedPath("output.pdf");
            ResizeResult result = await _pdfService.ResizePdfPagesAsync(
                inputFile,
                stagedPdf,
                settings.Password,
                new Progress<double>(_ => { }),
                cancellationToken);

            _output.Info($"Processed {result.InputPageCount} page(s): {result.OutputPageCount} valid output page(s), {result.Failures.Count} failure(s).");

            if (result.InputPageCount == 0)
            {
                _output.Warning("The PDF has no pages; no output was written.");
                return 0;
            }

            if (result.ValidPageCount == 0)
            {
                ReportFailures(result.Failures);
                _output.Warning("All pages are invalid; no output was written.");
                return 0;
            }

            if (result.Failures.Count > 0 || result.OutputPageCount != result.InputPageCount)
            {
                ReportFailures(result.Failures);
                _output.Error("Page processing failed; no output was written.");
                return 1;
            }

            OutputValidator.ValidatePdf(stagedPdf);
            IReadOnlyList<string> committed = transaction.Commit(
                [new PendingOutput(stagedPdf, finalPath)],
                mode,
                cancellationToken);

            string message = settings.Overwrite
                ? "Modified file overwritten to:"
                : "Saved resized PDF to:";
            _output.Success(message, committed[0]);
            return 0;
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

    private static string ResolvePath(string path)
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
