using iText.IO.Image;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Navigation;

using RanaPdfTool.Errors;
using RanaPdfTool.Models;
using RanaPdfTool.Output;
using RanaPdfTool.Utils;

namespace RanaPdfTool.Services;

/// <summary>Writes prepared images into deterministic PDF pages and directory bookmarks.</summary>
public sealed class PdfBookComposer(ICommandOutput output)
{
    private const double TargetPageWidth = 595.276;
    private readonly ICommandOutput _output = output;

    public MergeResult Compose(
        DirectoryNode rootNode,
        PreparedImageBatch batch,
        string outputPdfPath,
        MergeServiceOptions options,
        IProgress<int>? progress,
        CancellationToken cancellationToken)
    {
        var failures = new List<ProcessingFailure>(batch.Failures);
        int candidateCount = rootNode.TotalFileCount();
        if (candidateCount == 0)
            return new MergeResult(0, 0, failures, []);

        var bySource = new Dictionary<string, PreparedImage?>(StringComparer.Ordinal);
        var allPaths = NodeHelper.GetAllFileLists(rootNode).SelectMany(list => list).ToList();
        for (int i = 0; i < allPaths.Count; i++)
            bySource[allPaths[i]] = i < batch.Items.Count ? batch.Items[i] : null;

        if (!bySource.Values.Any(value => value != null))
            return new MergeResult(0, candidateCount, failures, []);

        int pageCount = 0;
        int completed = 0;
        var memoryBudget = new MemoryBudget(checked((long)options.MemoryBudgetMiB * 1024L * 1024L));

        try
        {
            using var writer = new PdfWriter(outputPdfPath);
            using var pdfDocument = new PdfDocument(writer);
            PdfOutline rootOutline = pdfDocument.GetOutlines(false);

            PdfPage? ProcessNode(DirectoryNode node, PdfOutline parentOutline, bool isRoot)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PdfOutline? outline = isRoot ? null : parentOutline.AddOutline(node.Name);
                PdfPage? firstPage = null;

                foreach (string sourcePath in node.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    PreparedImage? prepared = bySource.GetValueOrDefault(sourcePath);
                    if (prepared == null)
                    {
                        completed++;
                        progress?.Report(completed);
                        continue;
                    }

                    PdfPage? page = null;
                    IDisposable? budgetLease = null;
                    try
                    {
                        if (!prepared.ConvertedToJpeg
                            && prepared.Metadata.Extension.Equals("png", StringComparison.OrdinalIgnoreCase))
                        {
                            // Raw PNG embedding decodes the image inside iText; keep the same
                            // per-image charge, and reject an image larger than the whole budget
                            // before ImageDataFactory starts decoding.
                            budgetLease = memoryBudget.Acquire(prepared.Metadata.BilledBytes);
                        }
                        page = AddPage(pdfDocument, prepared, options);
                        firstPage ??= page;
                        pageCount++;
                        _output.Verbose($"{sourcePath}: ok");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        if (page != null)
                        {
                            try
                            {
                                pdfDocument.RemovePage(page);
                            }
                            catch
                            {
                            }
                        }
                        failures.Add(new ProcessingFailure(sourcePath, ex.Message));
                        _output.Verbose($"{sourcePath}: failed");
                    }
                    finally
                    {
                        budgetLease?.Dispose();
                        if (prepared.ConvertedToJpeg && !string.Equals(prepared.ImagePath, prepared.SourcePath, StringComparison.Ordinal))
                            TryDelete(prepared.ImagePath);
                        completed++;
                        progress?.Report(completed);
                    }
                }

                foreach (DirectoryNode child in node.Children)
                {
                    PdfPage? childFirst = ProcessNode(child, outline ?? parentOutline, isRoot: false);
                    firstPage ??= childFirst;
                }

                if (outline != null)
                {
                    if (firstPage != null)
                        outline.AddDestination(PdfExplicitDestination.CreateFit(firstPage));
                    else
                        outline.RemoveOutline();
                }

                return firstPage;
            }

            _ = ProcessNode(rootNode, rootOutline, isRoot: true);
        }
        catch (OperationCanceledException)
        {
            TryDelete(outputPdfPath);
            throw;
        }
        catch (Exception ex) when (ex is not OperationException)
        {
            TryDelete(outputPdfPath);
            throw new OperationException($"Failed to generate PDF: {ex.Message}", ex);
        }

        if (pageCount == 0)
        {
            TryDelete(outputPdfPath);
            return new MergeResult(0, candidateCount, failures, []);
        }

        return new MergeResult(pageCount, candidateCount, failures, []);
    }

    private PdfPage AddPage(PdfDocument pdfDocument, PreparedImage prepared, MergeServiceOptions options)
    {
        float displayWidth = prepared.DisplayWidth;
        float displayHeight = prepared.DisplayHeight;
        if (displayWidth <= 0 || displayHeight <= 0)
            throw new OperationException("Image has invalid dimensions.");

        double dpi = options.Dpi ?? prepared.Metadata.Dpi;
        if (!double.IsFinite(dpi) || dpi <= 0)
            dpi = 72;

        double pageWidth = options.Resize ? TargetPageWidth : displayWidth * 72.0 / dpi;
        double pageHeight = options.Resize
            ? TargetPageWidth * displayHeight / displayWidth
            : displayHeight * 72.0 / dpi;
        if (!(pageWidth > 0 && pageHeight > 0) || !double.IsFinite(pageWidth) || !double.IsFinite(pageHeight))
            throw new OperationException("Image produces an invalid page size.");

        ImageData imageData = ImageDataFactory.Create(prepared.ImagePath);
        float rawWidth = imageData.GetWidth();
        float rawHeight = imageData.GetHeight();
        int orientation = prepared.ConvertedToJpeg ? 1 : prepared.PlacementOrientation;
        (double a, double b, double c, double d, double e, double f, double orientedWidth, double orientedHeight) =
            OrientationMatrix(orientation, rawWidth, rawHeight);

        PdfPage page = pdfDocument.AddNewPage(new PageSize((float)pageWidth, (float)pageHeight));
        var canvas = new PdfCanvas(page);
        double scale = pageWidth / orientedWidth;
        try
        {
            canvas.SaveState();
            canvas.ConcatMatrix(scale, 0, 0, scale, 0, 0);
            canvas.ConcatMatrix(a, b, c, d, e, f);
            canvas.AddImageFittedIntoRectangle(imageData, new Rectangle(0, 0, rawWidth, rawHeight), false);
            canvas.RestoreState();
        }
        catch
        {
            if (pdfDocument.GetNumberOfPages() > 0)
                pdfDocument.RemovePage(page);
            throw;
        }

        return page;
    }

    private static (double a, double b, double c, double d, double e, double f, double width, double height)
        OrientationMatrix(int orientation, double width, double height)
    => orientation switch
        {
            2 => (-1, 0, 0, 1, width, 0, width, height),
            3 => (-1, 0, 0, -1, width, height, width, height),
            4 => (1, 0, 0, -1, 0, height, width, height),
            5 => (0, 1, 1, 0, 0, 0, height, width),
            6 => (0, -1, 1, 0, 0, width, height, width),
            7 => (0, -1, -1, 0, height, width, height, width),
            8 => (0, 1, -1, 0, height, 0, height, width),
            _ => (1, 0, 0, 1, 0, 0, width, height)
        };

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
