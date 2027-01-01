using iText.Kernel.Pdf;

using RanaPdfTool.Errors;
using RanaPdfTool.Models;
using RanaPdfTool.Services;

namespace RanaPdfTool.Tests;

public sealed class ResizePdfServiceTests
{
    private static readonly ResizePdfService Service = new();

    private static Task<ResizeResult> ResizeAsync(
        string input,
        string output,
        string? password = null,
        CancellationToken cancellationToken = default)
        => Service.ResizeAsync(input, output, password, cancellationToken);

    private static double[] TransformRect(double[] rect, double left, double bottom, double scale)
    {
        double x1 = (rect[0] - left) * scale;
        double y1 = (rect[1] - bottom) * scale;
        double x2 = (rect[2] - left) * scale;
        double y2 = (rect[3] - bottom) * scale;
        return [Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2)];
    }

    private static double[] TransformPoints(double[] points, double left, double bottom, double scale)
    {
        var result = new double[points.Length];
        for (int i = 0; i + 1 < points.Length; i += 2)
        {
            result[i] = (points[i] - left) * scale;
            result[i + 1] = (points[i + 1] - bottom) * scale;
        }

        return result;
    }

    private static double[] ReadNumbers(PdfDictionary dictionary, PdfName key)
    {
        PdfArray array = Assert.IsType<PdfArray>(dictionary.Get(key));
        return array.ToDoubleArray();
    }

    private static PdfDictionary ReadAnnotation(PdfPage page, int index)
    {
        PdfArray annotations = Assert.IsType<PdfArray>(page.GetPdfObject().Get(PdfName.Annots));
        return Assert.IsType<PdfDictionary>(annotations.GetAsDictionary(index));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task Resize_RotatedPage_UsesDisplayWidthAndPreservesRotationAndContentWrapping(int rotation)
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        double[] media = [-50, -30, 562, 762];
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            PdfPage page = ResizePdfFixtures.AddPage(document, media, rotate: rotation);
            ResizePdfFixtures.DrawLine(page);
        });
        byte[] originalBytes = File.ReadAllBytes(input);
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);

        Assert.Equal(1, result.InputPageCount);
        Assert.Equal(1, result.ValidPageCount);
        Assert.Equal(1, result.OutputPageCount);
        Assert.Empty(result.Failures);
        Assert.True(File.Exists(output));
        Assert.Equal(originalBytes, File.ReadAllBytes(input));

        double scale = 595.276 / (rotation is 0 or 180 ? 612.0 : 792.0);
        double[] expectedMedia = TransformRect(media, -50, -30, scale);

        using var reader = new PdfReader(output);
        using var document = new PdfDocument(reader);
        Assert.Equal(1, document.GetNumberOfPages());
        PdfDictionary pageDictionary = document.GetPage(1).GetPdfObject();
        Assert.Equal(rotation, pageDictionary.GetAsNumber(PdfName.Rotate)!.IntValue());
        Assert.False(pageDictionary.ContainsKey(PdfName.UserUnit));
        ResizePdfFixtures.AssertClose(expectedMedia, ReadNumbers(pageDictionary, PdfName.MediaBox));

        double outputWidth = expectedMedia[2] - expectedMedia[0];
        double outputHeight = expectedMedia[3] - expectedMedia[1];
        double displayWidth = rotation is 0 or 180 ? outputWidth : outputHeight;
        double displayHeight = rotation is 0 or 180 ? outputHeight : outputWidth;
        Assert.InRange(displayWidth, 595.276 - 0.01, 595.276 + 0.01);
        Assert.InRange(displayHeight, scale * (rotation is 0 or 180 ? 792.0 : 612.0) - 0.01, scale * (rotation is 0 or 180 ? 792.0 : 612.0) + 0.01);

        PdfPage page = document.GetPage(1);
        Assert.Equal(3, page.GetContentStreamCount());
        string first = System.Text.Encoding.ASCII.GetString(page.GetStreamBytes(0));
        string middle = System.Text.Encoding.ASCII.GetString(page.GetStreamBytes(1));
        string last = System.Text.Encoding.ASCII.GetString(page.GetStreamBytes(2));
        Assert.StartsWith("q", first.TrimStart());
        Assert.Contains(" cm", first);
        Assert.Contains(" m", middle);
        Assert.Equal("Q", last.Trim());
    }

    [Fact]
    public async Task Resize_CropBoxAndOptionalBoxes_UseTheSameTransformAndAbsentBoxesAreNotCreated()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        double[] media = [-100, -100, 512, 692];
        double[] crop = [0, 0, 400, 600];
        double[] trim = [10, 10, 390, 590];
        double[] bleed = [5, 5, 395, 595];
        double[] art = [20, 20, 380, 580];
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            PdfPage first = ResizePdfFixtures.AddPage(document, media, crop, trim, bleed, art);
            ResizePdfFixtures.DrawLine(first);
            PdfPage second = ResizePdfFixtures.AddPage(document, [0, 0, 200, 400]);
            ResizePdfFixtures.DrawLine(second);
        });
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);

        Assert.Equal(2, result.InputPageCount);
        Assert.Equal(2, result.ValidPageCount);
        Assert.Equal(2, result.OutputPageCount);
        Assert.Empty(result.Failures);

        double scale = 595.276 / 400.0;
        using var reader = new PdfReader(output);
        using var document = new PdfDocument(reader);
        Assert.Equal(2, document.GetNumberOfPages());
        PdfDictionary firstDictionary = document.GetPage(1).GetPdfObject();
        ResizePdfFixtures.AssertClose(TransformRect(media, 0, 0, scale), ReadNumbers(firstDictionary, PdfName.MediaBox));
        ResizePdfFixtures.AssertClose(TransformRect(crop, 0, 0, scale), ReadNumbers(firstDictionary, PdfName.CropBox));
        ResizePdfFixtures.AssertClose(TransformRect(trim, 0, 0, scale), ReadNumbers(firstDictionary, PdfName.TrimBox));
        ResizePdfFixtures.AssertClose(TransformRect(bleed, 0, 0, scale), ReadNumbers(firstDictionary, PdfName.BleedBox));
        ResizePdfFixtures.AssertClose(TransformRect(art, 0, 0, scale), ReadNumbers(firstDictionary, PdfName.ArtBox));
        double[] outputCrop = ReadNumbers(firstDictionary, PdfName.CropBox);
        double[] outputMedia = ReadNumbers(firstDictionary, PdfName.MediaBox);
        Assert.Equal(595.276, outputCrop[2] - outputCrop[0], 0.01);
        Assert.True(outputCrop[2] - outputCrop[0] < outputMedia[2] - outputMedia[0]);
        Assert.True(outputCrop[3] - outputCrop[1] < outputMedia[3] - outputMedia[1]);

        PdfDictionary secondDictionary = document.GetPage(2).GetPdfObject();
        Assert.False(secondDictionary.ContainsKey(PdfName.CropBox));
        Assert.False(secondDictionary.ContainsKey(PdfName.TrimBox));
        Assert.False(secondDictionary.ContainsKey(PdfName.BleedBox));
        Assert.False(secondDictionary.ContainsKey(PdfName.ArtBox));
        double secondScale = 595.276 / 200.0;
        ResizePdfFixtures.AssertClose(TransformRect([0, 0, 200, 400], 0, 0, secondScale), ReadNumbers(secondDictionary, PdfName.MediaBox));
    }

    [Fact]
    public async Task Resize_TransformsAnnotationCoordinatesAndPreservesAnnotationMetadata()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        double[] media = [0, 0, 612, 792];
        double[] crop = [50, 60, 562, 732];
        double[] linkRect = [100, 200, 300, 400];
        double[] linkQuad = [100, 400, 300, 400, 100, 200, 300, 200];
        double[] freeTextRect = [120, 130, 220, 230];
        double[] freeTextQuad = [120, 230, 220, 230, 120, 130, 220, 130];
        double[] inkRect = [10, 20, 90, 100];
        double[] ink1 = [10, 20, 30, 40, 50, 60];
        double[] ink2 = [70, 80, 90, 100];
        double[] lineL = [10, 20, 300, 400];
        double[] polygonVertices = [10, 20, 30, 40, 50, 60];
        double[] polyLineVertices = [1, 2, 3, 4];
        double[] redactQuad = [5, 6, 7, 8, 9, 10, 11, 12];
        double[] redactCloud = [13, 14, 15, 16, 17, 18];
        double[] widgetRect = [40, 50, 140, 70];

        ResizePdfFixtures.CreatePdf(input, document =>
        {
            PdfPage page = ResizePdfFixtures.AddPage(document, media, crop);
            ResizePdfFixtures.DrawLine(page);
            PdfIndirectReference pageRef = page.GetPdfObject().GetIndirectReference();

            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")),
                ("Subtype", ResizePdfFixtures.N("Link")),
                ("Rect", ResizePdfFixtures.Ar(linkRect)),
                ("QuadPoints", ResizePdfFixtures.Ar(linkQuad)),
                ("F", new PdfNumber(4)),
                ("A", ResizePdfFixtures.Dict(
                    ("S", ResizePdfFixtures.N("GoTo")),
                    ("D", ResizePdfFixtures.Objects(pageRef, ResizePdfFixtures.N("XYZ"), new PdfNumber(100), new PdfNumber(500), new PdfNumber(0)))))));
            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")),
                ("Subtype", ResizePdfFixtures.N("Link")),
                ("Rect", ResizePdfFixtures.Ar(10, 20, 30, 40)),
                ("A", ResizePdfFixtures.Dict(
                    ("S", ResizePdfFixtures.N("URI")),
                    ("URI", new PdfString("https://example.com"))))));
            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")), ("Subtype", ResizePdfFixtures.N("Text")),
                ("Rect", ResizePdfFixtures.Ar(70, 80, 90, 100)), ("F", new PdfNumber(4))));
            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")), ("Subtype", ResizePdfFixtures.N("FreeText")),
                ("Rect", ResizePdfFixtures.Ar(freeTextRect)), ("QuadPoints", ResizePdfFixtures.Ar(freeTextQuad))));
            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")), ("Subtype", ResizePdfFixtures.N("Ink")),
                ("Rect", ResizePdfFixtures.Ar(inkRect)),
                ("InkList", ResizePdfFixtures.Objects(ResizePdfFixtures.Ar(ink1), ResizePdfFixtures.Ar(ink2)))));
            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")), ("Subtype", ResizePdfFixtures.N("Line")),
                ("Rect", ResizePdfFixtures.Ar(10, 20, 300, 400)), ("L", ResizePdfFixtures.Ar(lineL))));
            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")), ("Subtype", ResizePdfFixtures.N("Polygon")),
                ("Rect", ResizePdfFixtures.Ar(10, 20, 50, 60)), ("Vertices", ResizePdfFixtures.Ar(polygonVertices))));
            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")), ("Subtype", ResizePdfFixtures.N("PolyLine")),
                ("Rect", ResizePdfFixtures.Ar(1, 2, 4, 4)), ("Vertices", ResizePdfFixtures.Ar(polyLineVertices))));
            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")), ("Subtype", ResizePdfFixtures.N("Redact")),
                ("Rect", ResizePdfFixtures.Ar(5, 6, 18, 18)),
                ("QuadPoints", ResizePdfFixtures.Ar(redactQuad)),
                ("CL", ResizePdfFixtures.Ar(redactCloud))));
            ResizePdfFixtures.AddAnnotation(page, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")), ("Subtype", ResizePdfFixtures.N("Popup")),
                ("Rect", ResizePdfFixtures.Ar(200, 300, 400, 450))));

            var widget = ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")), ("Subtype", ResizePdfFixtures.N("Widget")),
                ("FT", ResizePdfFixtures.N("Tx")), ("T", new PdfString("field1")),
                ("Rect", ResizePdfFixtures.Ar(widgetRect)), ("F", new PdfNumber(4)),
                ("P", pageRef));
            _ = widget.MakeIndirect(document);
            ResizePdfFixtures.AddAnnotation(page, widget);
            document.GetCatalog().GetPdfObject().Put(ResizePdfFixtures.N("AcroForm"), ResizePdfFixtures.Dict(
                ("Fields", ResizePdfFixtures.Objects(widget))));
        });

        string output = temp.Combine("out.pdf");
        ResizeResult result = await ResizeAsync(input, output);
        Assert.Equal(1, result.OutputPageCount);

        double scale = 595.276 / 512.0;
        const double left = 50;
        const double bottom = 60;
        using var reader = new PdfReader(output);
        using var document = new PdfDocument(reader);
        PdfPage outputPage = document.GetPage(1);
        PdfArray annotations = Assert.IsType<PdfArray>(outputPage.GetPdfObject().Get(PdfName.Annots));
        Assert.Equal(11, annotations.Size());

        PdfDictionary link = ReadAnnotation(outputPage, 0);
        ResizePdfFixtures.AssertClose(TransformRect(linkRect, left, bottom, scale), ReadNumbers(link, PdfName.Rect));
        ResizePdfFixtures.AssertClose(TransformPoints(linkQuad, left, bottom, scale), ReadNumbers(link, PdfName.QuadPoints));
        Assert.Equal(4, link.GetAsNumber(PdfName.F)!.IntValue());
        PdfDictionary gotoAction = Assert.IsType<PdfDictionary>(link.Get(PdfName.A));
        Assert.Equal(ResizePdfFixtures.N("GoTo"), gotoAction.GetAsName(PdfName.S));
        PdfArray destination = Assert.IsType<PdfArray>(gotoAction.Get(PdfName.D));
        Assert.Equal(ResizePdfFixtures.N("XYZ"), destination.GetAsName(1));
        Assert.Equal((100 - left) * scale, destination.GetAsNumber(2)!.DoubleValue(), 0.01);
        Assert.Equal((500 - bottom) * scale, destination.GetAsNumber(3)!.DoubleValue(), 0.01);
        Assert.Equal(0, destination.GetAsNumber(4)!.DoubleValue(), 0.01);
        Assert.Equal(outputPage.GetPdfObject().GetIndirectReference()!.GetObjNumber(), ((PdfIndirectReference)destination.Get(0, false)).GetObjNumber());

        PdfDictionary uriLink = ReadAnnotation(outputPage, 1);
        ResizePdfFixtures.AssertClose(TransformRect([10, 20, 30, 40], left, bottom, scale), ReadNumbers(uriLink, PdfName.Rect));
        PdfDictionary uriAction = Assert.IsType<PdfDictionary>(uriLink.Get(PdfName.A));
        Assert.Equal(ResizePdfFixtures.N("URI"), uriAction.GetAsName(PdfName.S));
        Assert.NotNull(uriAction.GetAsString(PdfName.URI));

        PdfDictionary text = ReadAnnotation(outputPage, 2);
        Assert.Equal(ResizePdfFixtures.N("Text"), text.GetAsName(PdfName.Subtype));
        ResizePdfFixtures.AssertClose(TransformRect([70, 80, 90, 100], left, bottom, scale), ReadNumbers(text, PdfName.Rect));
        Assert.Equal(4, text.GetAsNumber(PdfName.F)!.IntValue());

        PdfDictionary freeText = ReadAnnotation(outputPage, 3);
        ResizePdfFixtures.AssertClose(TransformRect(freeTextRect, left, bottom, scale), ReadNumbers(freeText, PdfName.Rect));
        ResizePdfFixtures.AssertClose(TransformPoints(freeTextQuad, left, bottom, scale), ReadNumbers(freeText, PdfName.QuadPoints));

        PdfDictionary ink = ReadAnnotation(outputPage, 4);
        ResizePdfFixtures.AssertClose(TransformRect(inkRect, left, bottom, scale), ReadNumbers(ink, PdfName.Rect));
        PdfArray inkList = Assert.IsType<PdfArray>(ink.Get(PdfName.InkList));
        ResizePdfFixtures.AssertClose(TransformPoints(ink1, left, bottom, scale), inkList.GetAsArray(0)!.ToDoubleArray());
        ResizePdfFixtures.AssertClose(TransformPoints(ink2, left, bottom, scale), inkList.GetAsArray(1)!.ToDoubleArray());

        PdfDictionary line = ReadAnnotation(outputPage, 5);
        ResizePdfFixtures.AssertClose(TransformPoints(lineL, left, bottom, scale), ReadNumbers(line, PdfName.L));
        PdfDictionary polygon = ReadAnnotation(outputPage, 6);
        ResizePdfFixtures.AssertClose(TransformPoints(polygonVertices, left, bottom, scale), ReadNumbers(polygon, PdfName.Vertices));
        PdfDictionary polyLine = ReadAnnotation(outputPage, 7);
        ResizePdfFixtures.AssertClose(TransformPoints(polyLineVertices, left, bottom, scale), ReadNumbers(polyLine, PdfName.Vertices));

        PdfDictionary redact = ReadAnnotation(outputPage, 8);
        ResizePdfFixtures.AssertClose(TransformPoints(redactQuad, left, bottom, scale), ReadNumbers(redact, PdfName.QuadPoints));
        ResizePdfFixtures.AssertClose(TransformPoints(redactCloud, left, bottom, scale), ReadNumbers(redact, PdfName.CL));

        PdfDictionary popup = ReadAnnotation(outputPage, 9);
        ResizePdfFixtures.AssertClose(TransformRect([200, 300, 400, 450], left, bottom, scale), ReadNumbers(popup, PdfName.Rect));

        PdfDictionary widget = ReadAnnotation(outputPage, 10);
        ResizePdfFixtures.AssertClose(TransformRect(widgetRect, left, bottom, scale), ReadNumbers(widget, PdfName.Rect));
        Assert.Equal(ResizePdfFixtures.N("Widget"), widget.GetAsName(PdfName.Subtype));
        Assert.Equal(ResizePdfFixtures.N("Tx"), widget.GetAsName(PdfName.FT));
        Assert.NotNull(widget.GetAsString(PdfName.T));
        Assert.Equal(4, widget.GetAsNumber(PdfName.F)!.IntValue());

        PdfDictionary acroForm = Assert.IsType<PdfDictionary>(document.GetCatalog().GetPdfObject().Get(PdfName.AcroForm));
        PdfArray fields = Assert.IsType<PdfArray>(acroForm.Get(PdfName.Fields));
        Assert.Equal(1, fields.Size());
        Assert.Equal(ResizePdfFixtures.N("Widget"), fields.GetAsDictionary(0)!.GetAsName(PdfName.Subtype));
        ResizePdfFixtures.AssertClose(TransformRect(widgetRect, left, bottom, scale), ReadNumbers(fields.GetAsDictionary(0)!, PdfName.Rect));
    }

    [Fact]
    public async Task Resize_TransformsOutlinesDestsNameTreeAndGoToActions()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            PdfPage first = ResizePdfFixtures.AddPage(document, [0, 0, 612, 792], [50, 60, 562, 732]);
            ResizePdfFixtures.DrawLine(first);
            PdfPage second = ResizePdfFixtures.AddPage(document, [-100, -100, 512, 692]);
            ResizePdfFixtures.DrawLine(second);
            PdfIndirectReference firstRef = first.GetPdfObject().GetIndirectReference()!;
            PdfIndirectReference secondRef = second.GetPdfObject().GetIndirectReference()!;
            PdfDictionary catalog = document.GetCatalog().GetPdfObject();

            var outlineRoot = ResizePdfFixtures.Dict(("Type", ResizePdfFixtures.N("Outlines")));
            _ = outlineRoot.MakeIndirect(document);
            var child = ResizePdfFixtures.Dict(
                ("Title", new PdfString("Child")),
                ("Dest", ResizePdfFixtures.Objects(secondRef, ResizePdfFixtures.N("FitH"), new PdfNumber(200))));
            _ = child.MakeIndirect(document);
            var item1 = ResizePdfFixtures.Dict(
                ("Title", new PdfString("Item 1")),
                ("Parent", outlineRoot),
                ("Dest", ResizePdfFixtures.Objects(firstRef, ResizePdfFixtures.N("XYZ"), new PdfNumber(100), new PdfNumber(700), new PdfNumber(0))),
                ("First", child));
            _ = item1.MakeIndirect(document);
            child.Put(ResizePdfFixtures.N("Parent"), item1);
            var item2 = ResizePdfFixtures.Dict(
                ("Title", new PdfString("Item 2")),
                ("Parent", outlineRoot),
                ("A", ResizePdfFixtures.Dict(
                    ("S", ResizePdfFixtures.N("GoTo")),
                    ("D", ResizePdfFixtures.Objects(secondRef, ResizePdfFixtures.N("FitR"), new PdfNumber(0), new PdfNumber(0), new PdfNumber(100), new PdfNumber(100))))));
            _ = item2.MakeIndirect(document);
            var item3 = ResizePdfFixtures.Dict(
                ("Title", new PdfString("Named")),
                ("Parent", outlineRoot),
                ("A", ResizePdfFixtures.Dict(
                    ("S", ResizePdfFixtures.N("GoTo")),
                    ("D", new PdfString("k1")))));
            _ = item3.MakeIndirect(document);
            item1.Put(ResizePdfFixtures.N("Next"), item2);
            item2.Put(ResizePdfFixtures.N("Next"), item3);
            outlineRoot.Put(ResizePdfFixtures.N("First"), item1);
            outlineRoot.Put(ResizePdfFixtures.N("Last"), item3);
            catalog.Put(ResizePdfFixtures.N("Outlines"), outlineRoot);

            var legacyDests = new PdfDictionary();
            legacyDests.Put(ResizePdfFixtures.N("legacy1"), ResizePdfFixtures.Objects(
                firstRef, ResizePdfFixtures.N("FitR"), new PdfNumber(10), new PdfNumber(20), new PdfNumber(110), new PdfNumber(220)));
            legacyDests.Put(ResizePdfFixtures.N("legacy2"), ResizePdfFixtures.Dict(
                ("D", ResizePdfFixtures.Objects(secondRef, ResizePdfFixtures.N("FitV"), new PdfNumber(50)))));
            catalog.Put(ResizePdfFixtures.N("Dests"), legacyDests);

            var leaf = ResizePdfFixtures.Dict(
                ("Limits", ResizePdfFixtures.Objects(new PdfString("k1"), new PdfString("k4"))),
                ("Names", ResizePdfFixtures.Objects(
                    new PdfString("k1"), ResizePdfFixtures.Objects(firstRef, ResizePdfFixtures.N("XYZ"), new PdfNumber(300), new PdfNumber(400), new PdfNumber(2)),
                    new PdfString("k2"), ResizePdfFixtures.Objects(secondRef, ResizePdfFixtures.N("FitBV"), new PdfNumber(30)),
                    new PdfString("k3"), ResizePdfFixtures.Objects(firstRef, ResizePdfFixtures.N("Fit"), new PdfNumber(999)),
                    new PdfString("k4"), ResizePdfFixtures.Objects(secondRef, ResizePdfFixtures.N("FitB")))));
            catalog.Put(ResizePdfFixtures.N("Names"), ResizePdfFixtures.Dict(
                ("Dests", ResizePdfFixtures.Dict(("Kids", ResizePdfFixtures.Objects(leaf))))));

            catalog.Put(ResizePdfFixtures.N("OpenAction"), ResizePdfFixtures.Objects(
                firstRef, ResizePdfFixtures.N("FitH"), new PdfNumber(500)));

            ResizePdfFixtures.AddAnnotation(second, ResizePdfFixtures.Dict(
                ("Type", ResizePdfFixtures.N("Annot")),
                ("Subtype", ResizePdfFixtures.N("Link")),
                ("Rect", ResizePdfFixtures.Ar(0, 0, 10, 10)),
                ("A", ResizePdfFixtures.Dict(
                    ("S", ResizePdfFixtures.N("GoToR")),
                    ("F", new PdfString("other.pdf")),
                    ("D", ResizePdfFixtures.Objects(secondRef, ResizePdfFixtures.N("FitR"), new PdfNumber(1), new PdfNumber(2), new PdfNumber(3), new PdfNumber(4)))))));
        });

        string output = temp.Combine("out.pdf");
        ResizeResult result = await ResizeAsync(input, output);
        Assert.Equal(2, result.OutputPageCount);

        const double scale1 = 595.276 / 512.0;
        const double left1 = 50;
        const double bottom1 = 60;
        const double scale2 = 595.276 / 612.0;
        const double left2 = -100;
        const double bottom2 = -100;
        double T1x(double x) => (x - left1) * scale1;
        double T1y(double y) => (y - bottom1) * scale1;
        double T2x(double x) => (x - left2) * scale2;
        double T2y(double y) => (y - bottom2) * scale2;

        using var reader = new PdfReader(output);
        using var document = new PdfDocument(reader);
        PdfDictionary catalog = document.GetCatalog().GetPdfObject();
        int firstPageNumber = document.GetPage(1).GetPdfObject().GetIndirectReference()!.GetObjNumber();
        int secondPageNumber = document.GetPage(2).GetPdfObject().GetIndirectReference()!.GetObjNumber();

        PdfDictionary outlines = Assert.IsType<PdfDictionary>(catalog.Get(PdfName.Outlines));
        PdfDictionary item1 = Assert.IsType<PdfDictionary>(outlines.Get(PdfName.First));
        PdfDictionary item2 = Assert.IsType<PdfDictionary>(item1.Get(PdfName.Next));
        PdfDictionary item3 = Assert.IsType<PdfDictionary>(item2.Get(PdfName.Next));
        PdfDictionary child = Assert.IsType<PdfDictionary>(item1.Get(PdfName.First));

        PdfArray item1Dest = Assert.IsType<PdfArray>(item1.Get(PdfName.Dest));
        Assert.Equal(firstPageNumber, ((PdfIndirectReference)item1Dest.Get(0, false)).GetObjNumber());
        Assert.Equal(ResizePdfFixtures.N("XYZ"), item1Dest.GetAsName(1));
        Assert.Equal(T1x(100), item1Dest.GetAsNumber(2)!.DoubleValue(), 0.01);
        Assert.Equal(T1y(700), item1Dest.GetAsNumber(3)!.DoubleValue(), 0.01);
        Assert.Equal(0, item1Dest.GetAsNumber(4)!.DoubleValue(), 0.01);

        PdfArray childDest = Assert.IsType<PdfArray>(child.Get(PdfName.Dest));
        Assert.Equal(secondPageNumber, ((PdfIndirectReference)childDest.Get(0, false)).GetObjNumber());
        Assert.Equal(ResizePdfFixtures.N("FitH"), childDest.GetAsName(1));
        Assert.Equal(T2y(200), childDest.GetAsNumber(2)!.DoubleValue(), 0.01);

        PdfDictionary item2Action = Assert.IsType<PdfDictionary>(item2.Get(PdfName.A));
        PdfArray item2Dest = Assert.IsType<PdfArray>(item2Action.Get(PdfName.D));
        Assert.Equal(ResizePdfFixtures.N("FitR"), item2Dest.GetAsName(1));
        ResizePdfFixtures.AssertClose(T2x(0), item2Dest.GetAsNumber(2)!.DoubleValue());
        ResizePdfFixtures.AssertClose(T2y(0), item2Dest.GetAsNumber(3)!.DoubleValue());
        ResizePdfFixtures.AssertClose(T2x(100), item2Dest.GetAsNumber(4)!.DoubleValue());
        ResizePdfFixtures.AssertClose(T2y(100), item2Dest.GetAsNumber(5)!.DoubleValue());

        PdfDictionary item3Action = Assert.IsType<PdfDictionary>(item3.Get(PdfName.A));
        Assert.IsType<PdfString>(item3Action.Get(PdfName.D));

        PdfDictionary legacyDests = Assert.IsType<PdfDictionary>(catalog.Get(PdfName.Dests));
        PdfArray legacy1 = Assert.IsType<PdfArray>(legacyDests.Get(ResizePdfFixtures.N("legacy1")));
        Assert.Equal(ResizePdfFixtures.N("FitR"), legacy1.GetAsName(1));
        Assert.Equal(T1x(10), legacy1.GetAsNumber(2)!.DoubleValue(), 0.01);
        Assert.Equal(T1y(20), legacy1.GetAsNumber(3)!.DoubleValue(), 0.01);
        Assert.Equal(T1x(110), legacy1.GetAsNumber(4)!.DoubleValue(), 0.01);
        Assert.Equal(T1y(220), legacy1.GetAsNumber(5)!.DoubleValue(), 0.01);
        PdfDictionary legacy2 = Assert.IsType<PdfDictionary>(legacyDests.Get(ResizePdfFixtures.N("legacy2")));
        PdfArray legacy2Dest = Assert.IsType<PdfArray>(legacy2.Get(PdfName.D));
        Assert.Equal(T2x(50), legacy2Dest.GetAsNumber(2)!.DoubleValue(), 0.01);

        PdfDictionary names = Assert.IsType<PdfDictionary>(catalog.Get(PdfName.Names));
        PdfDictionary namesRoot = Assert.IsType<PdfDictionary>(names.Get(PdfName.Dests));
        PdfDictionary namesLeaf = Assert.IsType<PdfDictionary>(Assert.IsType<PdfArray>(namesRoot.Get(PdfName.Kids)).GetAsDictionary(0));
        PdfArray namesArray = Assert.IsType<PdfArray>(namesLeaf.Get(PdfName.Names));
        PdfArray k1 = Assert.IsType<PdfArray>(namesArray.Get(1));
        Assert.Equal(T1x(300), k1.GetAsNumber(2)!.DoubleValue(), 0.01);
        Assert.Equal(T1y(400), k1.GetAsNumber(3)!.DoubleValue(), 0.01);
        Assert.Equal(2, k1.GetAsNumber(4)!.DoubleValue(), 0.01);
        PdfArray k2 = Assert.IsType<PdfArray>(namesArray.Get(3));
        Assert.Equal(T2x(30), k2.GetAsNumber(2)!.DoubleValue(), 0.01);
        PdfArray k3 = Assert.IsType<PdfArray>(namesArray.Get(5));
        Assert.Equal(ResizePdfFixtures.N("Fit"), k3.GetAsName(1));
        Assert.Equal(999, k3.GetAsNumber(2)!.DoubleValue(), 0.01);
        PdfArray k4 = Assert.IsType<PdfArray>(namesArray.Get(7));
        Assert.Equal(ResizePdfFixtures.N("FitB"), k4.GetAsName(1));

        PdfArray openAction = Assert.IsType<PdfArray>(catalog.Get(PdfName.OpenAction));
        Assert.Equal(ResizePdfFixtures.N("FitH"), openAction.GetAsName(1));
        Assert.Equal(T1y(500), openAction.GetAsNumber(2)!.DoubleValue(), 0.01);

        PdfDictionary goToR = ReadAnnotation(document.GetPage(2), 0);
        ResizePdfFixtures.AssertClose(TransformRect([0, 0, 10, 10], left2, bottom2, scale2), ReadNumbers(goToR, PdfName.Rect));
        PdfDictionary goToRAction = Assert.IsType<PdfDictionary>(goToR.Get(PdfName.A));
        Assert.Equal(ResizePdfFixtures.N("GoToR"), goToRAction.GetAsName(PdfName.S));
        PdfArray goToRDestination = Assert.IsType<PdfArray>(goToRAction.Get(PdfName.D));
        Assert.Equal(1, goToRDestination.GetAsNumber(2)!.DoubleValue(), 0.01);
        Assert.Equal(2, goToRDestination.GetAsNumber(3)!.DoubleValue(), 0.01);
        Assert.Equal(3, goToRDestination.GetAsNumber(4)!.DoubleValue(), 0.01);
        Assert.Equal(4, goToRDestination.GetAsNumber(5)!.DoubleValue(), 0.01);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task Resize_UserUnit_IsPreservedAndDisplayWidthStaysTarget(int rotation)
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            PdfPage page = ResizePdfFixtures.AddPage(document, [0, 0, 612, 792], rotate: rotation, userUnit: 2);
            ResizePdfFixtures.DrawLine(page);
        });
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);
        Assert.Equal(1, result.OutputPageCount);

        double sourceDisplayWidth = (rotation is 0 or 180 ? 612.0 : 792.0) * 2;
        double scale = 595.276 / sourceDisplayWidth;
        using var reader = new PdfReader(output);
        using var document = new PdfDocument(reader);
        PdfDictionary pageDictionary = document.GetPage(1).GetPdfObject();
        Assert.Equal(2, pageDictionary.GetAsNumber(PdfName.UserUnit)!.DoubleValue(), 6);
        Assert.Equal(rotation, pageDictionary.GetAsNumber(PdfName.Rotate)!.IntValue());
        double[] outputMedia = ReadNumbers(pageDictionary, PdfName.MediaBox);
        ResizePdfFixtures.AssertClose(TransformRect([0, 0, 612, 792], 0, 0, scale), outputMedia);
        double outputWidth = outputMedia[2] - outputMedia[0];
        double outputHeight = outputMedia[3] - outputMedia[1];
        double displayWidth = (rotation is 0 or 180 ? outputWidth : outputHeight) * 2;
        double displayHeight = (rotation is 0 or 180 ? outputHeight : outputWidth) * 2;
        Assert.Equal(595.276, displayWidth, 0.01);
        Assert.Equal((rotation is 0 or 180 ? 792.0 : 612.0) * scale * 2, displayHeight, 0.01);
    }

    [Fact]
    public async Task Resize_MixedValidAndInvalidPages_ReportsFailureAndWritesNoFile()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            PdfPage valid = ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]);
            ResizePdfFixtures.DrawLine(valid);
            PdfPage invalid = ResizePdfFixtures.AddPage(document, [0, 0, 0, 100]);
            ResizePdfFixtures.DrawLine(invalid);
        });
        byte[] originalBytes = File.ReadAllBytes(input);
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);

        Assert.Equal(2, result.InputPageCount);
        Assert.Equal(1, result.ValidPageCount);
        Assert.Equal(0, result.OutputPageCount);
        ProcessingFailure failure = Assert.Single(result.Failures);
        Assert.Equal(2, failure.PageNumber);
        Assert.Equal(input, failure.SourcePath);
        Assert.False(string.IsNullOrWhiteSpace(failure.Message));
        Assert.False(File.Exists(output));
        Assert.Equal(originalBytes, File.ReadAllBytes(input));
    }

    [Fact]
    public async Task Resize_AllPagesInvalid_ReportsEveryPageAndWritesNoFile()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            ResizePdfFixtures.AddPage(document, [0, 0, 0, 100]);
            ResizePdfFixtures.AddPage(document, [0, 0, 612, 792], rotate: 45);
        });
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);

        Assert.Equal(2, result.InputPageCount);
        Assert.Equal(0, result.ValidPageCount);
        Assert.Equal(0, result.OutputPageCount);
        Assert.Equal([1, 2], result.Failures.Select(f => f.PageNumber!.Value).ToArray());
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task Resize_ZeroPagePdf_ReturnsEmptyResultWithoutFile()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("empty.pdf");
        ResizePdfFixtures.CreateZeroPagePdf(input);
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);

        Assert.Equal(0, result.InputPageCount);
        Assert.Equal(0, result.ValidPageCount);
        Assert.Equal(0, result.OutputPageCount);
        Assert.Empty(result.Failures);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task Resize_InvalidPageGeometryVariants_AreReportedAsPageFailures()
    {
        var cases = new (string Name, Action<PdfDocument> Build)[]
        {
            ("zero-width", document => ResizePdfFixtures.AddPage(document, [0, 0, 0, 100])),
            ("zero-height", document => ResizePdfFixtures.AddPage(document, [0, 0, 100, 0])),
            ("huge-height", document => ResizePdfFixtures.AddPage(document, [0, 0, 1, 1e9])),
            ("over-width", document => ResizePdfFixtures.AddPage(document, [0, 0, 14400.001, 100])),
            ("rotation-45", document => ResizePdfFixtures.AddPage(document, [0, 0, 612, 792], rotate: 45)),
            ("rotation-name", document => ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]).Put(PdfName.Rotate, ResizePdfFixtures.N("90"))),
            ("userunit-zero", document => ResizePdfFixtures.AddPage(document, [0, 0, 612, 792], userUnit: 0)),
            ("userunit-negative", document => ResizePdfFixtures.AddPage(document, [0, 0, 612, 792], userUnit: -1)),
            ("userunit-name", document => ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]).Put(PdfName.UserUnit, ResizePdfFixtures.N("2"))),
            ("disjoint-crop", document => ResizePdfFixtures.AddPage(document, [0, 0, 100, 100], [200, 200, 300, 300])),
            ("missing-media", document => ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]).Remove(PdfName.MediaBox)),
            ("post-transform-limit", document => ResizePdfFixtures.AddPage(document, [0, 0, 1e9, 100], [0, 0, 100, 100])),
        };

        foreach ((string name, Action<PdfDocument> build) in cases)
        {
            using var temp = new ResizeTempDirectory();
            string input = temp.Combine(name + ".pdf");
            ResizePdfFixtures.CreatePdf(input, build);
            string output = temp.Combine(name + "_out.pdf");

            ResizeResult result = await ResizeAsync(input, output);

            Assert.True(result.InputPageCount == 1, name);
            Assert.True(result.ValidPageCount == 0, name);
            Assert.True(result.OutputPageCount == 0, name);
            ProcessingFailure failure = Assert.Single(result.Failures);
            Assert.True(failure.PageNumber == 1, name);
            Assert.False(File.Exists(output), name);
        }
    }

    [Fact]
    public async Task Resize_14400PointBoundaryPage_IsAccepted()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        ResizePdfFixtures.CreatePdf(input, document => ResizePdfFixtures.AddPage(document, [0, 0, 14400, 100]));
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);

        Assert.Equal(1, result.OutputPageCount);
        using var reader = new PdfReader(output);
        using var document = new PdfDocument(reader);
        double[] media = ReadNumbers(document.GetPage(1).GetPdfObject(), PdfName.MediaBox);
        Assert.Equal(595.276, media[2] - media[0], 0.01);
    }

    [Fact]
    public async Task Resize_EncryptedPdf_AcceptsUserOrOwnerPassword()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("encrypted.pdf");
        ResizePdfFixtures.CreateEncryptedPdf(input, "user-pw", "owner-pw", document =>
        {
            PdfPage page = ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]);
            ResizePdfFixtures.DrawLine(page);
        });

        string userOutput = temp.Combine("user_out.pdf");
        ResizeResult userResult = await ResizeAsync(input, userOutput, "user-pw");
        Assert.Equal(1, userResult.OutputPageCount);
        Assert.True(File.Exists(userOutput));

        string ownerOutput = temp.Combine("owner_out.pdf");
        ResizeResult ownerResult = await ResizeAsync(input, ownerOutput, "owner-pw");
        Assert.Equal(1, ownerResult.OutputPageCount);
        Assert.True(File.Exists(ownerOutput));

        using var reader = new PdfReader(userOutput);
        using var document = new PdfDocument(reader);
        Assert.Equal(1, document.GetNumberOfPages());
        Assert.False(reader.IsEncrypted());
        double[] media = ReadNumbers(document.GetPage(1).GetPdfObject(), PdfName.MediaBox);
        Assert.Equal(595.276, media[2] - media[0], 0.01);
    }

    [Fact]
    public async Task Resize_EncryptedPdf_MissingOrWrongPassword_ThrowsPdfPasswordExceptionWithoutFile()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("encrypted.pdf");
        ResizePdfFixtures.CreateEncryptedPdf(input, "user-pw", "owner-pw", document =>
        {
            ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]);
        });

        string missingOutput = temp.Combine("missing_out.pdf");
        PdfPasswordException missing = await Assert.ThrowsAsync<PdfPasswordException>(() => ResizeAsync(input, missingOutput));
        Assert.Contains("--password", missing.Message);
        Assert.DoesNotContain("iText", missing.Message);
        Assert.False(File.Exists(missingOutput));

        string wrongOutput = temp.Combine("wrong_out.pdf");
        PdfPasswordException wrong = await Assert.ThrowsAsync<PdfPasswordException>(() => ResizeAsync(input, wrongOutput, "wrong-pw"));
        Assert.Contains("--password", wrong.Message);
        Assert.DoesNotContain("iText", wrong.Message);
        Assert.False(File.Exists(wrongOutput));
    }

    [Fact]
    public async Task Resize_OwnerPasswordOnlyPdf_FollowsReaderBehavior()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("owner-only.pdf");
        ResizePdfFixtures.CreateEncryptedPdf(input, string.Empty, "owner-pw", document =>
        {
            ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]);
        });

        // iText can open this PDF with the empty user password; permissions are not enforced.
        string noPasswordOutput = temp.Combine("none_out.pdf");
        ResizeResult noPasswordResult = await ResizeAsync(input, noPasswordOutput);
        Assert.Equal(1, noPasswordResult.OutputPageCount);
        Assert.True(File.Exists(noPasswordOutput));

        string ownerOutput = temp.Combine("owner_out.pdf");
        ResizeResult ownerResult = await ResizeAsync(input, ownerOutput, "owner-pw");
        Assert.Equal(1, ownerResult.OutputPageCount);
        Assert.True(File.Exists(ownerOutput));

        string wrongOutput = temp.Combine("wrong_out.pdf");
        _ = await Assert.ThrowsAsync<PdfPasswordException>(() => ResizeAsync(input, wrongOutput, "wrong-pw"));
        Assert.False(File.Exists(wrongOutput));
    }

    [Fact]
    public async Task Resize_MissingOrCorruptInput_ThrowsOperationExceptionWithoutFile()
    {
        using var temp = new ResizeTempDirectory();
        string missingInput = temp.Combine("missing.pdf");
        string missingOutput = temp.Combine("missing_out.pdf");
        _ = await Assert.ThrowsAsync<OperationException>(() => ResizeAsync(missingInput, missingOutput));
        Assert.False(File.Exists(missingOutput));

        string corruptInput = temp.Combine("corrupt.pdf");
        File.WriteAllText(corruptInput, "this is not a PDF file");
        string corruptOutput = temp.Combine("corrupt_out.pdf");
        OperationException corrupt = await Assert.ThrowsAsync<OperationException>(() => ResizeAsync(corruptInput, corruptOutput));
        Assert.DoesNotContain("iText", corrupt.Message);
        Assert.False(File.Exists(corruptOutput));
        Assert.Equal("this is not a PDF file", File.ReadAllText(corruptInput));
    }

    [Fact]
    public async Task Resize_UnwritableOutputOrSamePath_ThrowsOperationExceptionAndKeepsInput()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        ResizePdfFixtures.CreatePdf(input, document => ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]));
        byte[] originalBytes = File.ReadAllBytes(input);

        string missingDirectoryOutput = temp.Combine("no-such-dir", "out.pdf");
        _ = await Assert.ThrowsAsync<OperationException>(() => ResizeAsync(input, missingDirectoryOutput));
        Assert.False(File.Exists(missingDirectoryOutput));
        Assert.Equal(originalBytes, File.ReadAllBytes(input));

        _ = await Assert.ThrowsAsync<OperationException>(() => ResizeAsync(input, input));
        Assert.Equal(originalBytes, File.ReadAllBytes(input));
    }

    [Fact]
    public async Task Resize_PreCancelledToken_ThrowsAndWritesNothing()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        ResizePdfFixtures.CreatePdf(input, document => ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]));
        byte[] originalBytes = File.ReadAllBytes(input);
        string output = temp.Combine("out.pdf");
        using var source = new CancellationTokenSource();
        source.Cancel();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ResizeAsync(input, output, cancellationToken: source.Token));
        Assert.False(File.Exists(output));
        Assert.Equal(originalBytes, File.ReadAllBytes(input));
    }

    [Fact]
    public async Task Resize_ReportsInspectAndResizeStages()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]);
            ResizePdfFixtures.AddPage(document, [0, 0, 100, 200]);
        });
        string output = temp.Combine("out.pdf");
        var commandOutput = new FakeCommandOutput();
        var service = new ResizePdfService(commandOutput);

        ResizeResult result = await service.ResizeAsync(input, output, null, CancellationToken.None);

        Assert.Equal(2, result.OutputPageCount);
        Assert.Collection(
            commandOutput.Stages,
            stage =>
            {
                Assert.Equal("Inspecting pages", stage.Description);
                Assert.Equal(2, stage.Total);
                Assert.Equal(2, stage.Advances);
                Assert.True(stage.Completed);
            },
            stage =>
            {
                Assert.Equal("Resizing pages", stage.Description);
                Assert.Equal(2, stage.Total);
                Assert.Equal(2, stage.Advances);
                Assert.True(stage.Completed);
            });
    }

    [Fact]
    public async Task Resize_MultipleContentStreams_AllWrappedByOuterQAndQ()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("input.pdf");
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            PdfPage page = ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]);
            ResizePdfFixtures.DrawLine(page);
            ResizePdfFixtures.DrawSecondContentStream(page);
        });
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);
        Assert.Equal(1, result.OutputPageCount);

        using var reader = new PdfReader(output);
        using var document = new PdfDocument(reader);
        PdfPage page = document.GetPage(1);
        Assert.Equal(4, page.GetContentStreamCount());
        string first = System.Text.Encoding.ASCII.GetString(page.GetStreamBytes(0));
        string last = System.Text.Encoding.ASCII.GetString(page.GetStreamBytes(page.GetContentStreamCount() - 1));
        Assert.StartsWith("q", first.TrimStart());
        Assert.Equal("Q", last.Trim());
        Assert.Contains(" m", System.Text.Encoding.ASCII.GetString(page.GetStreamBytes(1)));
        Assert.Contains(" m", System.Text.Encoding.ASCII.GetString(page.GetStreamBytes(2)));
    }

    [Fact]
    public async Task Resize_InheritedPageAttributes_AreReadFromParentAndWrapped()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("inherited.pdf");
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            PdfPage page = ResizePdfFixtures.AddPage(document, [0, 0, 612, 792], rotate: 90);
            PdfDictionary pageDictionary = page.GetPdfObject();
            PdfDictionary parent = Assert.IsType<PdfDictionary>(pageDictionary.Get(PdfName.Parent));
            pageDictionary.Remove(PdfName.MediaBox);
            pageDictionary.Remove(PdfName.Rotate);
            parent.Put(PdfName.MediaBox, ResizePdfFixtures.Ar(-10, -20, 602, 772));
            parent.Put(PdfName.Rotate, ResizePdfFixtures.Num(90));
        });
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);
        Assert.Equal(1, result.OutputPageCount);

        double scale = 595.276 / 792.0;
        using var reader = new PdfReader(output);
        using var document = new PdfDocument(reader);
        PdfDictionary outputDictionary = document.GetPage(1).GetPdfObject();
        ResizePdfFixtures.AssertClose(TransformRect([-10, -20, 602, 772], -10, -20, scale), ReadNumbers(outputDictionary, PdfName.MediaBox));
        Assert.Equal(90, document.GetPage(1).GetRotation());
        Assert.False(outputDictionary.ContainsKey(PdfName.Rotate));
        Assert.False(outputDictionary.ContainsKey(PdfName.CropBox));
        double[] media = ReadNumbers(outputDictionary, PdfName.MediaBox);
        Assert.Equal(595.276, media[3] - media[1], 0.01);
    }

    [Fact]
    public async Task Resize_PageWithoutContentStreams_IsStillWrappedInQAndQ()
    {
        using var temp = new ResizeTempDirectory();
        string input = temp.Combine("blank.pdf");
        ResizePdfFixtures.CreatePdf(input, document =>
        {
            PdfPage page = ResizePdfFixtures.AddPage(document, [0, 0, 612, 792]);
            page.GetPdfObject().Remove(PdfName.Contents);
        });
        string output = temp.Combine("out.pdf");

        ResizeResult result = await ResizeAsync(input, output);
        Assert.Equal(1, result.OutputPageCount);

        using var reader = new PdfReader(output);
        using var document = new PdfDocument(reader);
        PdfPage page = document.GetPage(1);
        Assert.Equal(2, page.GetContentStreamCount());
        string first = System.Text.Encoding.ASCII.GetString(page.GetStreamBytes(0));
        string last = System.Text.Encoding.ASCII.GetString(page.GetStreamBytes(1));
        Assert.StartsWith("q", first.TrimStart());
        Assert.Contains(" cm", first);
        Assert.Equal("Q", last.Trim());
    }

}
