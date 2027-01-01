using System.Globalization;
using System.Text;

using iText.Kernel.Exceptions;
using iText.Kernel.Pdf;

using RanaPdfTool.Errors;
using RanaPdfTool.Geometry;
using RanaPdfTool.Models;
using RanaPdfTool.Output;

namespace RanaPdfTool.Services;

/// <summary>
/// Resizes every page of a PDF to the 595.276 pt target display width. Geometry validation and
/// coordinate math live in <see cref="PageGeometry"/>; this service only reads and rewrites PDF
/// objects and writes the staged output file supplied by the caller.
/// </summary>
public sealed class ResizePdfService
{
    private readonly ICommandOutput? _output;

    public ResizePdfService(ICommandOutput? output = null)
    {
        _output = output;
    }

    /// <summary>
    /// Validates and resizes all pages. The output is written only when every page is valid and the
    /// input has at least one page; otherwise the result reports the failed pages and no file is written.
    /// Only <paramref name="outputPdfPath"/> is written; the input file is never modified.
    /// </summary>
    public async Task<ResizeResult> ResizeAsync(
        string inputPdfPath,
        string outputPdfPath,
        string? password,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputPdfPath);
        ArgumentException.ThrowIfNullOrEmpty(outputPdfPath);
        cancellationToken.ThrowIfCancellationRequested();

        if (PathsReferToSameFile(inputPdfPath, outputPdfPath))
            throw new OperationException("The output path must differ from the input PDF path.");

        int inputPageCount = ReadPageCount(inputPdfPath, password);

        if (inputPageCount == 0)
            return new ResizeResult(0, 0, 0, Array.Empty<ProcessingFailure>());

        PageInspection inspection = await RunStageAsync(
            "Inspecting pages",
            inputPageCount,
            handle => Task.Run(
                () => InspectPages(inputPdfPath, password, inputPageCount, handle, cancellationToken),
                cancellationToken)).ConfigureAwait(false);

        if (inspection.Failures.Count > 0)
        {
            // A single invalid page means no PDF may be produced at all (UPDATE_GUIDE.md 3.10).
            return new ResizeResult(inputPageCount, inspection.Geometries.Count, 0, inspection.Failures.ToArray());
        }

        try
        {
            await RunStageAsync(
                "Resizing pages",
                inputPageCount,
                handle => Task.Run(
                    () =>
                    {
                        TransformDocument(inputPdfPath, outputPdfPath, password, inspection.Geometries, handle, cancellationToken);
                        VerifyOutput(outputPdfPath, inputPageCount);
                        return true;
                    },
                    cancellationToken)).ConfigureAwait(false);
        }
        catch
        {
            TryDeleteFile(outputPdfPath);
            throw;
        }

        return new ResizeResult(inputPageCount, inspection.Geometries.Count, inspection.Geometries.Count, Array.Empty<ProcessingFailure>());
    }

    private Task<T> RunStageAsync<T>(string description, long? total, Func<IProgressHandle, Task<T>> operation)
        => _output is null
            ? operation(NullProgressHandle.Instance)
            : _output.RunStageAsync(description, total, operation);

    private static int ReadPageCount(string inputPdfPath, string? password)
    {
        using PdfReader reader = OpenReader(inputPdfPath, password);
        using PdfDocument document = OpenDocument(reader, inputPdfPath, password, forWriting: false);
        try
        {
            return document.GetNumberOfPages();
        }
        catch (Exception ex) when (ex is not OperationException and not PdfPasswordException and not OperationCanceledException)
        {
            throw new OperationException($"Could not read PDF '{inputPdfPath}'.", ex);
        }
    }

    private PageInspection InspectPages(
        string inputPdfPath,
        string? password,
        int inputPageCount,
        IProgressHandle? progress,
        CancellationToken cancellationToken)
    {
        var failures = new List<ProcessingFailure>();
        var geometries = new List<PageGeometry>();

        using PdfReader reader = OpenReader(inputPdfPath, password);
        using PdfDocument document = OpenDocument(reader, inputPdfPath, password, forWriting: false);
        for (int pageNumber = 1; pageNumber <= inputPageCount; pageNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            PdfPage page;
            try
            {
                page = document.GetPage(pageNumber);
            }
            catch (Exception ex) when (ex is not OperationException and not PdfPasswordException and not OperationCanceledException)
            {
                throw new OperationException($"Could not read page {pageNumber} of PDF '{inputPdfPath}'.", ex);
            }

            _output?.Verbose($"{inputPdfPath}: page {pageNumber}: start");

            PageGeometryResult geometryResult = PageGeometry.Create(ReadPageInput(page));
            if (geometryResult.Geometry is null)
            {
                failures.Add(new ProcessingFailure(inputPdfPath, geometryResult.Message, pageNumber));
                _output?.Verbose($"{inputPdfPath}: page {pageNumber}: failed");
            }
            else
            {
                geometries.Add(geometryResult.Geometry);
                _output?.Verbose($"{inputPdfPath}: page {pageNumber}: ok");
            }

            progress?.Advance();
        }

        return new PageInspection(geometries, failures);
    }

    private static void TransformDocument(
        string inputPdfPath,
        string outputPdfPath,
        string? password,
        IReadOnlyList<PageGeometry> geometries,
        IProgressHandle? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using PdfReader reader = OpenReader(inputPdfPath, password);
        PdfWriter writer;
        try
        {
            writer = new PdfWriter(outputPdfPath);
        }
        catch (Exception ex)
        {
            throw new OperationException($"Could not create output PDF '{outputPdfPath}'.", ex);
        }

        using (writer)
        {
            using PdfDocument document = OpenDocument(reader, inputPdfPath, password, forWriting: true, writer);

            int pageCount = document.GetNumberOfPages();
            if (pageCount != geometries.Count)
                throw new OperationException("The PDF page count changed while it was being processed.");

            var lookup = new PageLookup(geometries);
            for (int pageNumber = 1; pageNumber <= pageCount; pageNumber++)
            {
                PdfDictionary pageDictionary = document.GetPage(pageNumber).GetPdfObject();
                lookup.Add(pageDictionary, geometries[pageNumber - 1]);
            }

            var state = new TransformState();
            for (int pageNumber = 1; pageNumber <= pageCount; pageNumber++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ApplyPageTransform(document.GetPage(pageNumber), geometries[pageNumber - 1], lookup, state);
                progress?.Advance();
            }

            cancellationToken.ThrowIfCancellationRequested();
            TransformCatalog(document.GetCatalog().GetPdfObject(), lookup, state);

            document.Close();
        }
    }

    private static PdfReader OpenReader(string inputPdfPath, string? password)
    {
        try
        {
            var properties = new ReaderProperties();
            if (!string.IsNullOrEmpty(password))
                properties.SetPassword(Encoding.UTF8.GetBytes(password));

            var reader = new PdfReader(inputPdfPath, properties);
            // Permission bits are not enforced as access control (UPDATE_GUIDE.md 3.11): a user
            // password is enough to read and rewrite the document, while a missing/wrong user
            // password is still rejected by iText's encryption layer.
            reader.SetUnethicalReading(true);
            return reader;
        }
        catch (BadPasswordException ex)
        {
            throw CreatePasswordException(password, ex);
        }
        catch (Exception ex) when (ex is not OperationException and not PdfPasswordException)
        {
            throw new OperationException($"Could not open PDF '{inputPdfPath}'. Ensure the file exists and is a valid PDF.", ex);
        }
    }

    private static PdfDocument OpenDocument(
        PdfReader reader,
        string inputPdfPath,
        string? password,
        bool forWriting,
        PdfWriter? writer = null)
    {
        try
        {
            return forWriting ? new PdfDocument(reader, writer!) : new PdfDocument(reader);
        }
        catch (BadPasswordException ex)
        {
            if (forWriting && !string.IsNullOrEmpty(password))
            {
                throw new PdfPasswordException(
                    "The PDF could not be modified with the supplied password. Provide the owner password with --password.",
                    ex);
            }

            throw CreatePasswordException(password, ex);
        }
        catch (Exception ex) when (ex is not OperationException and not PdfPasswordException)
        {
            throw new OperationException($"Could not open PDF '{inputPdfPath}'. The file may be damaged or is not a valid PDF.", ex);
        }
    }

    private static PdfPasswordException CreatePasswordException(string? suppliedPassword, Exception inner)
    {
        string message = string.IsNullOrEmpty(suppliedPassword)
            ? "This PDF is encrypted and requires a password. Provide the user or owner password with --password."
            : "The supplied PDF password is incorrect. Provide the correct user or owner password with --password.";
        return new PdfPasswordException(message, inner);
    }

    private static void VerifyOutput(string outputPdfPath, int expectedPageCount)
    {
        try
        {
            using PdfReader reader = new PdfReader(outputPdfPath);
            using PdfDocument document = new PdfDocument(reader);
            int actualPageCount = document.GetNumberOfPages();
            if (actualPageCount != expectedPageCount)
                throw new OperationException($"The resized PDF contains {actualPageCount} pages instead of {expectedPageCount}.");
        }
        catch (OperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new OperationException("The resized PDF could not be reopened for verification.", ex);
        }
    }

    private static void ApplyPageTransform(
        PdfPage page,
        PageGeometry geometry,
        PageLookup lookup,
        TransformState state)
    {
        PdfDictionary pageDictionary = page.GetPdfObject();
        PageTransform transform = geometry.Transform;

        // Only rewrite boxes that exist: MediaBox is required, CropBox only when defined, and the
        // optional boxes only when present in the source page.
        _ = page.Put(PdfName.MediaBox, ToPdfArray(geometry.OutputMediaBox));
        if (geometry.HasCropBox)
            _ = page.Put(PdfName.CropBox, ToPdfArray(geometry.OutputCropBox));
        if (geometry.OutputTrimBox.HasValue)
            _ = page.Put(PdfName.TrimBox, ToPdfArray(geometry.OutputTrimBox.Value));
        if (geometry.OutputBleedBox.HasValue)
            _ = page.Put(PdfName.BleedBox, ToPdfArray(geometry.OutputBleedBox.Value));
        if (geometry.OutputArtBox.HasValue)
            _ = page.Put(PdfName.ArtBox, ToPdfArray(geometry.OutputArtBox.Value));

        // Wrap every existing content stream in an outer q ... Q with T as the CTM.
        PdfStream before = page.NewContentStreamBefore();
        before.SetData(Encoding.ASCII.GetBytes(BuildContentPrefix(transform)));
        PdfStream after = page.NewContentStreamAfter();
        after.SetData(Encoding.ASCII.GetBytes("\nQ\n"));

        TransformAnnotations(pageDictionary, transform, lookup, state);
        TransformAdditionalActions(pageDictionary, lookup, state);
        TransformDestsDictionary(pageDictionary, lookup, state);
    }

    private static void TransformAnnotations(
        PdfDictionary pageDictionary,
        PageTransform transform,
        PageLookup lookup,
        TransformState state)
    {
        PdfArray? annotations = Dereference(pageDictionary.Get(PdfName.Annots, false)) as PdfArray;
        if (annotations is null)
            return;

        for (int i = 0; i < annotations.Size(); i++)
        {
            PdfDictionary? annotation = Dereference(annotations.Get(i, false)) as PdfDictionary;
            if (annotation is null)
                continue;

            TransformAnnotationCoordinates(annotation, transform, state);
            TransformDestination(annotation.Get(PdfName.Dest, false), lookup, state);
            TransformAction(annotation.Get(PdfName.A, false), lookup, state);
            TransformAdditionalActions(annotation, lookup, state);
        }
    }

    private static void TransformAnnotationCoordinates(PdfDictionary annotation, PageTransform transform, TransformState state)
    {
        TransformRectangleEntry(annotation, PdfName.Rect, transform, state);
        TransformPointEntry(annotation, PdfName.QuadPoints, transform, state);
        TransformPointEntry(annotation, PdfName.L, transform, state);
        TransformPointEntry(annotation, PdfName.Vertices, transform, state);
        TransformPointEntry(annotation, PdfName.CL, transform, state);
        TransformInkListEntry(annotation, PdfName.InkList, transform, state);
    }

    private static void TransformDestsDictionary(PdfDictionary container, PageLookup lookup, TransformState state)
    {
        PdfDictionary? dests = Dereference(container.Get(PdfName.Dests, false)) as PdfDictionary;
        if (dests is null || !state.VisitedNodes.Add(dests))
            return;

        foreach (PdfName key in dests.KeySet().ToList())
            TransformDestination(dests.Get(key, false), lookup, state);
    }

    private static void TransformCatalog(PdfDictionary catalog, PageLookup lookup, TransformState state)
    {
        PdfObject? openAction = catalog.Get(PdfName.OpenAction, false);
        if (Dereference(openAction) is PdfArray)
            TransformDestination(openAction, lookup, state);
        else
            TransformAction(openAction, lookup, state);

        TransformDestsDictionary(catalog, lookup, state);
        TransformNamesDestsTree(catalog, lookup, state);
        TransformOutlines(catalog, lookup, state);
        TransformAcroFormFields(catalog, lookup, state);
    }

    private static void TransformOutlines(PdfDictionary catalog, PageLookup lookup, TransformState state)
    {
        PdfDictionary? outlines = Dereference(catalog.Get(PdfName.Outlines, false)) as PdfDictionary;
        if (outlines is null)
            return;

        var stack = new Stack<PdfObject?>();
        stack.Push(outlines.Get(PdfName.First, false));
        int guard = 0;
        while (stack.Count > 0 && guard++ < 1_000_000)
        {
            if (Dereference(stack.Pop()) is not PdfDictionary item || !state.VisitedNodes.Add(item))
                continue;

            TransformDestination(item.Get(PdfName.Dest, false), lookup, state);
            TransformAction(item.Get(PdfName.A, false), lookup, state);

            PdfObject? first = item.Get(PdfName.First, false);
            if (first is not null && Dereference(first) is not null)
                stack.Push(first);
            PdfObject? next = item.Get(PdfName.Next, false);
            if (next is not null && Dereference(next) is PdfDictionary)
                stack.Push(next);
        }
    }

    private static void TransformNamesDestsTree(PdfDictionary catalog, PageLookup lookup, TransformState state)
    {
        if (Dereference(catalog.Get(PdfName.Names, false)) is not PdfDictionary names)
            return;
        if (Dereference(names.Get(PdfName.Dests, false)) is not PdfDictionary root)
            return;

        var stack = new Stack<PdfDictionary>();
        stack.Push(root);
        int guard = 0;
        while (stack.Count > 0 && guard++ < 1_000_000)
        {
            PdfDictionary node = stack.Pop();
            if (!state.VisitedNodes.Add(node))
                continue;

            if (Dereference(node.Get(PdfName.Names, false)) is PdfArray nameArray)
            {
                for (int i = 0; i + 1 < nameArray.Size(); i += 2)
                    TransformDestination(nameArray.Get(i + 1, false), lookup, state);
            }

            if (Dereference(node.Get(PdfName.Kids, false)) is PdfArray kids)
            {
                for (int i = 0; i < kids.Size(); i++)
                {
                    if (Dereference(kids.Get(i, false)) is PdfDictionary kid)
                        stack.Push(kid);
                }
            }
        }
    }

    private static void TransformAcroFormFields(PdfDictionary catalog, PageLookup lookup, TransformState state)
    {
        if (Dereference(catalog.Get(PdfName.AcroForm, false)) is not PdfDictionary acroForm)
            return;
        if (Dereference(acroForm.Get(PdfName.Fields, false)) is not PdfArray fields)
            return;

        var stack = new Stack<PdfArray>();
        stack.Push(fields);
        int guard = 0;
        while (stack.Count > 0 && guard++ < 1_000_000)
        {
            PdfArray array = stack.Pop();
            if (!state.VisitedNodes.Add(array))
                continue;

            for (int i = 0; i < array.Size(); i++)
            {
                if (Dereference(array.Get(i, false)) is not PdfDictionary field || !state.VisitedNodes.Add(field))
                    continue;

                // Merged field/widget dictionaries are usually also listed in the page /Annots
                // array; the visited-array bookkeeping prevents transforming their coordinates twice.
                // A field that is not in /Annots is mapped through its /P page when available.
                if (lookup.ResolvePage(field.Get(PdfName.P, false)) is PageGeometry fieldGeometry)
                {
                    TransformRectangleEntry(field, PdfName.Rect, fieldGeometry.Transform, state);
                    TransformPointEntry(field, PdfName.QuadPoints, fieldGeometry.Transform, state);
                }

                TransformDestination(field.Get(PdfName.Dest, false), lookup, state);
                TransformAction(field.Get(PdfName.A, false), lookup, state);
                TransformAdditionalActions(field, lookup, state);

                if (Dereference(field.Get(PdfName.Kids, false)) is PdfArray kids)
                    stack.Push(kids);
            }
        }
    }

    private static void TransformRectangleEntry(PdfDictionary dictionary, PdfName key, PageTransform transform, TransformState state)
    {
        if (Dereference(dictionary.Get(key, false)) is not PdfArray array || array.Size() != 4)
            return;
        if (!state.VisitedArrays.Add(array))
            return;
        if (!TryReadNumbers(array, out double[] values))
            return;

        WriteNumbers(array, transform.ApplyToRectangle(values));
    }

    private static void TransformPointEntry(PdfDictionary dictionary, PdfName key, PageTransform transform, TransformState state)
    {
        if (Dereference(dictionary.Get(key, false)) is not PdfArray array)
            return;
        if (!state.VisitedArrays.Add(array))
            return;
        if (array.Size() % 2 != 0 || !TryReadNumbers(array, out double[] values))
            return;

        WriteNumbers(array, transform.ApplyToPointList(values));
    }

    private static void TransformInkListEntry(PdfDictionary dictionary, PdfName key, PageTransform transform, TransformState state)
    {
        if (Dereference(dictionary.Get(key, false)) is not PdfArray outer || !state.VisitedArrays.Add(outer))
            return;

        for (int i = 0; i < outer.Size(); i++)
        {
            if (Dereference(outer.Get(i, false)) is not PdfArray points || !state.VisitedArrays.Add(points))
                continue;
            if (points.Size() % 2 != 0 || !TryReadNumbers(points, out double[] values))
                continue;

            WriteNumbers(points, transform.ApplyToPointList(values));
        }
    }

    private static void TransformAdditionalActions(PdfDictionary dictionary, PageLookup lookup, TransformState state)
    {
        if (Dereference(dictionary.Get(PdfName.AA, false)) is not PdfDictionary actions)
            return;
        if (!state.VisitedActionDictionaries.Add(actions))
            return;

        foreach (PdfName key in actions.KeySet().ToList())
            TransformAction(actions.Get(key, false), lookup, state);
    }

    private static void TransformAction(PdfObject? rawAction, PageLookup lookup, TransformState state)
    {
        PdfObject? actionObject = Dereference(rawAction);
        if (actionObject is PdfArray actionArray)
        {
            for (int i = 0; i < actionArray.Size(); i++)
                TransformAction(actionArray.Get(i, false), lookup, state);
            return;
        }

        if (actionObject is not PdfDictionary action || !state.VisitedActions.Add(action))
            return;

        if (Dereference(action.Get(PdfName.S, false)) is PdfName actionType && actionType.Equals(PdfName.GoTo))
            TransformDestination(action.Get(PdfName.D, false), lookup, state);

        TransformAction(action.Get(PdfName.Next, false), lookup, state);
    }

    private static void TransformDestination(PdfObject? rawDestination, PageLookup lookup, TransformState state)
    {
        PdfObject? destination = Dereference(rawDestination);
        if (destination is PdfArray destinationArray)
        {
            TransformDestinationArray(destinationArray, lookup, state);
            return;
        }

        if (destination is PdfDictionary destinationDictionary && state.VisitedDestinationDictionaries.Add(destinationDictionary))
            TransformDestination(destinationDictionary.Get(PdfName.D, false), lookup, state);
        // PdfName / PdfString destinations are named destinations; their targets are transformed
        // in /Dests or the /Names /Dests tree. Non-GoTo actions never reach this method.
    }

    private static void TransformDestinationArray(PdfArray destination, PageLookup lookup, TransformState state)
    {
        if (destination.Size() < 2 || !state.VisitedArrays.Add(destination))
            return;

        PageGeometry? geometry = lookup.ResolvePage(destination.Get(0, false));
        if (geometry is null)
            return;
        if (Dereference(destination.Get(1, false)) is not PdfName kindName)
            return;

        DestinationKind kind = PageTransform.ParseDestinationKind(kindName.GetValue());
        int operandCount = kind switch
        {
            DestinationKind.Xyz => 3,
            DestinationKind.FitR => 4,
            DestinationKind.FitH or DestinationKind.FitBH or DestinationKind.FitV or DestinationKind.FitBV => 1,
            _ => 0,
        };
        if (operandCount == 0)
            return;

        int available = Math.Min(operandCount, destination.Size() - 2);
        if (available <= 0)
            return;

        var operands = new double?[available];
        for (int i = 0; i < available; i++)
        {
            PdfObject? element = Dereference(destination.Get(2 + i, false));
            if (element is null || element.IsNull())
            {
                operands[i] = null;
                continue;
            }

            if (element is PdfNumber number)
            {
                operands[i] = number.DoubleValue();
                continue;
            }

            return; // Unexpected operand type: leave the destination untouched.
        }

        double?[] transformed = geometry.Transform.ApplyToDestination(kind, operands);
        for (int i = 0; i < available; i++)
        {
            if (operands[i].HasValue && transformed[i].HasValue)
                destination.Set(2 + i, CreateNumber(transformed[i]!.Value));
        }
    }

    private static string BuildContentPrefix(PageTransform transform)
    {
        var builder = new StringBuilder();
        builder.Append("q\n");
        builder.Append(FormatNumber(transform.Scale)).Append(" 0 0 ").Append(FormatNumber(transform.Scale)).Append(' ');
        builder.Append(FormatNumber(transform.OffsetX)).Append(' ').Append(FormatNumber(transform.OffsetY)).Append(" cm\n");
        return builder.ToString();
    }

    private static string FormatNumber(double value)
    {
        if (value == 0)
            return "0";
        // Fixed-point notation only: PDF content streams do not accept exponent notation.
        string text = value.ToString("0.################", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    private static PdfArray ToPdfArray(GeoRectangle rectangle)
    {
        var array = new PdfArray();
        array.Add(CreateNumber(rectangle.Left));
        array.Add(CreateNumber(rectangle.Bottom));
        array.Add(CreateNumber(rectangle.Right));
        array.Add(CreateNumber(rectangle.Top));
        return array;
    }

    // iText's PdfNumber(double) serializes with low precision; build the number from its exact
    // fixed-point textual form so box and destination coordinates stay within 0.01 pt.
    private static PdfNumber CreateNumber(double value)
        => new(Encoding.ASCII.GetBytes(FormatNumber(value)));

    private static bool TryReadNumbers(PdfArray array, out double[] values)
    {
        int size = array.Size();
        var result = new double[size];
        for (int i = 0; i < size; i++)
        {
            if (Dereference(array.Get(i, false)) is not PdfNumber number)
            {
                values = Array.Empty<double>();
                return false;
            }

            double value = number.DoubleValue();
            if (!double.IsFinite(value))
            {
                values = Array.Empty<double>();
                return false;
            }

            result[i] = value;
        }

        values = result;
        return true;
    }

    private static void WriteNumbers(PdfArray array, IReadOnlyList<double> values)
    {
        for (int i = 0; i < values.Count && i < array.Size(); i++)
            array.Set(i, CreateNumber(values[i]));
    }

    private static PageGeometryInput ReadPageInput(PdfPage page)
    {
        PdfDictionary pageDictionary = page.GetPdfObject();
        return new PageGeometryInput
        {
            MediaBox = ReadBox(GetInherited(pageDictionary, PdfName.MediaBox)),
            CropBox = ReadBox(GetInherited(pageDictionary, PdfName.CropBox)),
            TrimBox = ReadBox(Dereference(pageDictionary.Get(PdfName.TrimBox, false))),
            BleedBox = ReadBox(Dereference(pageDictionary.Get(PdfName.BleedBox, false))),
            ArtBox = ReadBox(Dereference(pageDictionary.Get(PdfName.ArtBox, false))),
            Rotate = ReadNumber(GetInherited(pageDictionary, PdfName.Rotate)),
            UserUnit = ReadNumber(Dereference(pageDictionary.Get(PdfName.UserUnit, false))),
        };
    }

    private static PdfObject? GetInherited(PdfDictionary pageDictionary, PdfName key)
    {
        PdfDictionary? current = pageDictionary;
        int guard = 0;
        while (current is not null && guard++ < 256)
        {
            PdfObject? value = Dereference(current.Get(key, false));
            if (value is not null && !value.IsNull())
                return value;
            current = Dereference(current.Get(PdfName.Parent, false)) as PdfDictionary;
        }

        return null;
    }

    private static double[]? ReadBox(PdfObject? value)
    {
        if (value is null || value.IsNull())
            return null;
        if (value is not PdfArray array)
            return [double.NaN]; // present but not an array -> invalid box

        var numbers = new double[array.Size()];
        for (int i = 0; i < array.Size(); i++)
            numbers[i] = Dereference(array.Get(i, false)) is PdfNumber number ? number.DoubleValue() : double.NaN;
        return numbers;
    }

    private static double? ReadNumber(PdfObject? value)
    {
        if (value is null || value.IsNull())
            return null;
        if (value is PdfNumber number)
            return number.DoubleValue();
        return double.NaN; // present but not a number -> invalid
    }

    private static PdfObject? Dereference(PdfObject? value)
    {
        int guard = 0;
        while (value is PdfIndirectReference reference && guard++ < 64)
            value = reference.GetRefersTo();
        return value;
    }

    private static bool PathsReferToSameFile(string firstPath, string secondPath)
    {
        try
        {
            StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return string.Equals(Path.GetFullPath(firstPath), Path.GetFullPath(secondPath), comparison);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup of a staged/partial output; never hide the original failure.
        }
    }

    /// <summary>Looks up the page geometry for a destination's page reference.</summary>
    private sealed record PageInspection(List<PageGeometry> Geometries, List<ProcessingFailure> Failures);

    private sealed class PageLookup
    {
        private readonly Dictionary<long, PageGeometry> _byReference = new();
        private readonly Dictionary<PdfDictionary, PageGeometry> _byDictionary = new(ReferenceEqualityComparer.Instance);
        private readonly IReadOnlyList<PageGeometry> _byIndex;

        public PageLookup(IReadOnlyList<PageGeometry> byIndex)
        {
            _byIndex = byIndex;
        }

        public void Add(PdfDictionary pageDictionary, PageGeometry geometry)
        {
            _byDictionary[pageDictionary] = geometry;
            PdfIndirectReference? reference = pageDictionary.GetIndirectReference();
            if (reference is not null)
                _byReference[ReferenceKey(reference)] = geometry;
        }

        public PageGeometry? ResolvePage(PdfObject? rawPage)
        {
            if (rawPage is PdfIndirectReference reference)
            {
                if (_byReference.TryGetValue(ReferenceKey(reference), out PageGeometry? byReference))
                    return byReference;
                rawPage = Dereference(reference);
            }

            if (rawPage is PdfDictionary dictionary)
            {
                if (_byDictionary.TryGetValue(dictionary, out PageGeometry? byDictionary))
                    return byDictionary;
                PdfIndirectReference? dictionaryReference = dictionary.GetIndirectReference();
                if (dictionaryReference is not null && _byReference.TryGetValue(ReferenceKey(dictionaryReference), out PageGeometry? fromDictionaryReference))
                    return fromDictionaryReference;
            }

            if (rawPage is PdfNumber pageNumber)
            {
                int index = pageNumber.IntValue();
                if (index >= 1 && index <= _byIndex.Count)
                    return _byIndex[index - 1];
            }

            return null;
        }

        private static long ReferenceKey(PdfIndirectReference reference)
            => ((long)reference.GetObjNumber() << 20) | (uint)(reference.GetGenNumber() & 0xFFFFF);
    }

    private sealed class TransformState
    {
        public HashSet<PdfObject> VisitedArrays { get; } = new(ReferenceEqualityComparer.Instance);

        public HashSet<PdfObject> VisitedActions { get; } = new(ReferenceEqualityComparer.Instance);

        public HashSet<PdfObject> VisitedActionDictionaries { get; } = new(ReferenceEqualityComparer.Instance);

        public HashSet<PdfObject> VisitedNodes { get; } = new(ReferenceEqualityComparer.Instance);

        public HashSet<PdfObject> VisitedDestinationDictionaries { get; } = new(ReferenceEqualityComparer.Instance);
    }
}
