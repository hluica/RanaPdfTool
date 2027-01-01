using System.Text;

using iText.Kernel.Pdf;

using RanaPdfTool.Errors;
using RanaPdfTool.Extraction;
using RanaPdfTool.Models;
using RanaPdfTool.Output;

namespace RanaPdfTool.Services;

/// <summary>
/// Extracts images from a PDF by painting order (content streams, Form XObjects, inline images)
/// into the caller supplied staging directory. Never writes outside that directory.
/// </summary>
public sealed class PdfImageExtractor
{
    private readonly ICommandOutput? _output;

    public PdfImageExtractor(ICommandOutput? output = null)
    {
        _output = output;
    }

    public async Task<ExtractResult> ExtractAsync(
        string inputPdfPath,
        string stagingDirectory,
        ExtractServiceOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inputPdfPath);
        ArgumentNullException.ThrowIfNull(stagingDirectory);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        var readerProperties = new ReaderProperties();
        if (!string.IsNullOrEmpty(options.Password))
            readerProperties.SetPassword(Encoding.UTF8.GetBytes(options.Password));

        PdfReader? reader = null;
        PdfDocument? document = null;
        try
        {
            int pageCount;
            try
            {
                reader = new PdfReader(inputPdfPath, readerProperties);
                reader.SetUnethicalReading(true);
                document = new PdfDocument(reader);
                pageCount = document.GetNumberOfPages();
            }
            catch (Exception ex) when (IsPasswordFailure(ex))
            {
                throw new PdfPasswordException(BuildPasswordMessage(options.Password), ex);
            }
            catch (Exception ex)
            {
                throw new OperationException($"Unable to open PDF '{Path.GetFileName(inputPdfPath)}': {SanitizeMessage(ex.Message)}", ex);
            }

            if (pageCount <= 0)
                return ExtractPages(document, pageCount, inputPdfPath, stagingDirectory, options, null, cancellationToken);

            return await RunStageAsync(
                "Extracting images",
                pageCount,
                handle => Task.Run(
                    () => ExtractPages(document, pageCount, inputPdfPath, stagingDirectory, options, handle, cancellationToken),
                    cancellationToken)).ConfigureAwait(false);
        }
        finally
        {
            try { document?.Close(); } catch { /* read-only cleanup must not mask the result */ }
            try { reader?.Close(); } catch { /* read-only cleanup must not mask the result */ }
        }
    }

    private Task<T> RunStageAsync<T>(string description, long? total, Func<IProgressHandle, Task<T>> operation)
        => _output is null
            ? operation(NullProgressHandle.Instance)
            : _output.RunStageAsync(description, total, operation);

    private ExtractResult ExtractPages(
        PdfDocument document,
        int pageCount,
        string inputPdfPath,
        string stagingDirectory,
        ExtractServiceOptions options,
        IProgressHandle? progress,
        CancellationToken cancellationToken)
    {
        var files = new List<GeneratedFile>();
        var failures = new List<ProcessingFailure>();
        var warnings = new List<string>();
        bool stagingCreated = false;

        if (pageCount <= 0)
        {
            warnings.Add("The PDF contains no pages, so no images were extracted.");
            return new ExtractResult(0, 0, files, failures, warnings);
        }

        for (int pageNumber = 1; pageNumber <= pageCount; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            PageWalkResult walk;
            try
            {
                PdfPage page = document.GetPage(pageNumber);
                walk = ImageContentWalker.Walk(page, pageNumber, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures.Add(new ProcessingFailure(
                    inputPdfPath,
                    $"Page {pageNumber}: failed to parse page content: {SanitizeMessage(ex.Message)}",
                    pageNumber));
                progress?.Advance();
                continue;
            }

            warnings.AddRange(walk.Warnings);

            int imageNumber = 0;
            foreach (ImageOccurrence occurrence in walk.Images)
            {
                cancellationToken.ThrowIfCancellationRequested();
                imageNumber++;
                string baseName = $"page_{pageNumber}_img_{imageNumber}";
                _output?.Verbose($"{baseName}: start");

                try
                {
                    ImageExportResult exported = PdfImageExporter.Export(occurrence.Stream, occurrence.Resources, options);

                    if (!stagingCreated)
                    {
                        try
                        {
                            Directory.CreateDirectory(stagingDirectory);
                        }
                        catch (Exception ex)
                        {
                            throw new OperationException($"Unable to create staging directory: {SanitizeMessage(ex.Message)}", ex);
                        }

                        stagingCreated = true;
                    }

                    string fileName = baseName + "." + exported.Extension;
                    string stagedPath = Path.Combine(stagingDirectory, fileName);
                    File.WriteAllBytes(stagedPath, exported.Bytes);
                    files.Add(new GeneratedFile(stagedPath, fileName));
                    _output?.Verbose($"{baseName}: ok");

                    if (exported.Warning != null)
                        warnings.Add($"Page {pageNumber}, image {imageNumber}: {exported.Warning}");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (OperationException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _output?.Verbose($"{baseName}: failed");
                    failures.Add(new ProcessingFailure(
                        inputPdfPath,
                        $"Page {pageNumber}, image {imageNumber}: {SanitizeMessage(ex.Message)}",
                        pageNumber,
                        imageNumber));
                }
            }

            progress?.Advance();
        }

        if (files.Count == 0 && failures.Count == 0)
            warnings.Add("No images were found in the PDF.");

        return new ExtractResult(pageCount, files.Count, files, failures, warnings);
    }

    private static bool IsPasswordFailure(Exception exception)
    {
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            string typeName = current.GetType().Name;
            if (typeName.Contains("BadPassword", StringComparison.OrdinalIgnoreCase)
                || typeName.Contains("PasswordException", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string message = current.Message ?? string.Empty;
            if (message.Contains("password", StringComparison.OrdinalIgnoreCase)
                && (message.Contains("incorrect", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("wrong", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("bad", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("required", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("encrypted", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static string BuildPasswordMessage(string? password)
    {
        return string.IsNullOrEmpty(password)
            ? "The PDF is encrypted and requires a password. Provide the user or owner password with --password."
            : "The supplied PDF password is incorrect. Provide the correct user or owner password with --password.";
    }

    private static string SanitizeMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return "unknown error";
        return message.Replace("\r", " ").Replace("\n", " ").Trim();
    }
}
