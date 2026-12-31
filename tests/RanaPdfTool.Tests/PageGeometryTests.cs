using RanaPdfTool.Geometry;

namespace RanaPdfTool.Tests;

public sealed class PageGeometryTests
{
    private const double Target = PageGeometry.TargetPageWidth;

    private static PageGeometryResult Create(
        double[]? mediaBox,
        double[]? cropBox = null,
        double? rotate = null,
        double? userUnit = null,
        double[]? trimBox = null,
        double[]? bleedBox = null,
        double[]? artBox = null)
        => PageGeometry.Create(new PageGeometryInput
        {
            MediaBox = mediaBox,
            CropBox = cropBox,
            TrimBox = trimBox,
            BleedBox = bleedBox,
            ArtBox = artBox,
            Rotate = rotate,
            UserUnit = userUnit,
        });

    private static PageGeometry Valid(
        double[] mediaBox,
        double[]? cropBox = null,
        double? rotate = null,
        double? userUnit = null,
        double[]? trimBox = null,
        double[]? bleedBox = null,
        double[]? artBox = null)
    {
        PageGeometryResult result = Create(mediaBox, cropBox, rotate, userUnit, trimBox, bleedBox, artBox);
        Assert.True(result.IsValid, result.Message);
        Assert.Equal(PageGeometryError.None, result.Error);
        return Assert.IsType<PageGeometry>(result.Geometry);
    }

    private static double[] ExpectedRectangle(double[] source, double left, double bottom, double scale)
    {
        double x1 = (source[0] - left) * scale;
        double y1 = (source[1] - bottom) * scale;
        double x2 = (source[2] - left) * scale;
        double y2 = (source[3] - bottom) * scale;
        return [Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2)];
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 90)]
    [InlineData(180, 180)]
    [InlineData(270, 270)]
    [InlineData(-90, 270)]
    [InlineData(450, 90)]
    [InlineData(360, 0)]
    [InlineData(-180, 180)]
    [InlineData(-450, 270)]
    public void Rotation_IsNormalized(double raw, int expected)
    {
        Assert.True(PageGeometry.TryNormalizeRotation(raw, out int normalized));
        Assert.Equal(expected, normalized);
        PageGeometry geometry = Valid([0, 0, 612, 792], rotate: raw);
        Assert.Equal(expected, geometry.Rotation);
    }

    [Theory]
    [InlineData(45)]
    [InlineData(90.5)]
    [InlineData(1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Rotation_InvalidValues_AreRejected(double raw)
    {
        Assert.False(PageGeometry.TryNormalizeRotation(raw, out _));
        PageGeometryResult result = Create([0, 0, 612, 792], rotate: raw);
        Assert.Null(result.Geometry);
        Assert.Equal(PageGeometryError.InvalidRotation, result.Error);
    }

    [Fact]
    public void MediaBox_MissingOrDegenerateOrNonFinite_IsInvalid()
    {
        double[]?[] invalidBoxes =
        [
            null,
            [],
            [0, 0, 100],
            [0, 0, 100, 100, 100],
            [0, 0, 0, 100],
            [0, 0, 100, 0],
            [double.NaN, 0, 100, 100],
            [0, 0, double.PositiveInfinity, 100],
            [0, 0, 100, double.NegativeInfinity],
        ];

        foreach (double[]? box in invalidBoxes)
        {
            PageGeometryResult result = Create(box);
            Assert.Null(result.Geometry);
            Assert.Equal(PageGeometryError.InvalidMediaBox, result.Error);
        }
    }

    [Fact]
    public void MediaBox_ReversedCorners_AreNormalized()
    {
        PageGeometry geometry = Valid([100, 200, 0, 0]);
        Assert.Equal(new GeoRectangle(0, 0, 100, 200), geometry.MediaBox);
        Assert.Equal(100, geometry.MediaBox.Width);
        Assert.Equal(200, geometry.MediaBox.Height);
    }

    [Fact]
    public void CropBox_Missing_DefaultsToMediaBox()
    {
        PageGeometry geometry = Valid([0, 0, 612, 792]);
        Assert.False(geometry.HasCropBox);
        Assert.Equal(geometry.MediaBox, geometry.CropBox);
        Assert.Equal(geometry.MediaBox, geometry.VisibleBox);
        Assert.Equal(geometry.OutputMediaBox, geometry.OutputCropBox);
        Assert.Equal(geometry.OutputMediaBox, geometry.OutputVisibleBox);
        Assert.Equal(Target, geometry.DisplayWidth, 6);
    }

    [Fact]
    public void CropBox_Inset_UsesVisibleBoxForScaleAndOffsets()
    {
        double[] media = [0, 0, 612, 792];
        double[] crop = [50, 60, 562, 732];
        PageGeometry geometry = Valid(media, crop);
        double scale = Target / 512.0;

        Assert.True(geometry.HasCropBox);
        Assert.Equal(scale, geometry.Scale, 12);
        Assert.Equal(50, geometry.VisibleBox.Left);
        Assert.Equal(60, geometry.VisibleBox.Bottom);
        Assert.Equal(512, geometry.VisibleBox.Width);
        Assert.Equal(672, geometry.VisibleBox.Height);
        Assert.Equal(-scale * 50, geometry.Transform.OffsetX, 12);
        Assert.Equal(-scale * 60, geometry.Transform.OffsetY, 12);
        Assert.Equal(0, geometry.Transform.ApplyX(geometry.VisibleBox.Left), 12);
        Assert.Equal(0, geometry.Transform.ApplyY(geometry.VisibleBox.Bottom), 12);

        ResizePdfFixtures.AssertClose(ExpectedRectangle(media, 50, 60, scale), geometry.OutputMediaBox.ToArray(), 1e-9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle(crop, 50, 60, scale), geometry.OutputCropBox.ToArray(), 1e-9);
        ResizePdfFixtures.AssertClose([0, 0, Target, 672 * scale], geometry.OutputCropBox.ToArray(), 1e-9);
        Assert.Equal(Target, geometry.DisplayWidth, 9);
        Assert.Equal(672 * scale, geometry.DisplayHeight, 9);
        // CropBox stays inset relative to MediaBox: it is not widened to the whole page.
        Assert.True(geometry.OutputCropBox.Width < geometry.OutputMediaBox.Width);
        Assert.True(geometry.OutputCropBox.Height < geometry.OutputMediaBox.Height);
    }

    [Fact]
    public void CropBox_LargerThanMediaBox_IsIntersectedWithMediaBox()
    {
        PageGeometry geometry = Valid([0, 0, 100, 100], [-50, -50, 150, 150]);
        Assert.Equal(new GeoRectangle(0, 0, 100, 100), geometry.VisibleBox);
        Assert.Equal(Target, geometry.OutputVisibleBox.Width, 9);
        Assert.Equal(Target, geometry.OutputVisibleBox.Height, 9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle([0, 0, 100, 100], 0, 0, Target / 100), geometry.OutputMediaBox.ToArray(), 1e-9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle([-50, -50, 150, 150], 0, 0, Target / 100), geometry.OutputCropBox.ToArray(), 1e-9);
    }

    [Fact]
    public void CropBox_DisjointFromMediaBox_IsEmptyVisibleBox()
    {
        PageGeometryResult result = Create([0, 0, 100, 100], [200, 200, 300, 300]);
        Assert.Null(result.Geometry);
        Assert.Equal(PageGeometryError.EmptyVisibleBox, result.Error);
    }

    [Fact]
    public void CropBox_TouchingEdgeOnly_IsEmptyVisibleBox()
    {
        PageGeometryResult result = Create([0, 0, 100, 100], [100, 0, 200, 100]);
        Assert.Null(result.Geometry);
        Assert.Equal(PageGeometryError.EmptyVisibleBox, result.Error);
    }

    [Fact]
    public void CropBox_Malformed_IsInvalidCropBox()
    {
        foreach (double[] crop in new double[][] { [], [0, 0, 100], [0, 0, 100, double.NaN] })
        {
            PageGeometryResult result = Create([0, 0, 612, 792], crop);
            Assert.Null(result.Geometry);
            Assert.Equal(PageGeometryError.InvalidCropBox, result.Error);
        }
    }

    [Theory]
    [InlineData(0, 612, 612, 792)]
    [InlineData(90, 792, 612, 792)]
    [InlineData(180, 612, 612, 792)]
    [InlineData(270, 792, 612, 792)]
    public void Rotation_UsesRotatedDisplayWidthForScale(int rotation, double displayedSourceWidth, double mediaWidth, double mediaHeight)
    {
        PageGeometry geometry = Valid([0, 0, mediaWidth, mediaHeight], rotate: rotation);
        double scale = Target / displayedSourceWidth;

        Assert.Equal(scale, geometry.Scale, 12);
        Assert.Equal(Target, geometry.DisplayWidth, 9);
        Assert.Equal(mediaWidth * scale, geometry.OutputVisibleBox.Width, 9);
        Assert.Equal(mediaHeight * scale, geometry.OutputVisibleBox.Height, 9);
        Assert.Equal(Target, geometry.OutputVisibleBox.Width * geometry.OutputVisibleBox.Height / geometry.DisplayHeight, 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Rotation_WithCropBox_PreservesAspectRatioAndTargetWidth(int rotation)
    {
        double[] media = [0, 0, 612, 792];
        double[] crop = [50, 60, 562, 732];
        PageGeometry geometry = Valid(media, crop, rotate: rotation);
        double scale = Target / (rotation is 0 or 180 ? 512.0 : 672.0);

        Assert.Equal(rotation, geometry.Rotation);
        Assert.Equal(Target, geometry.DisplayWidth, 9);
        Assert.Equal(scale * 512.0, geometry.OutputVisibleBox.Width, 9);
        Assert.Equal(scale * 672.0, geometry.OutputVisibleBox.Height, 9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle(media, 50, 60, scale), geometry.OutputMediaBox.ToArray(), 1e-9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle(crop, 50, 60, scale), geometry.OutputCropBox.ToArray(), 1e-9);
        Assert.Equal(512.0 * scale * 672.0 * scale, geometry.OutputVisibleBox.Width * geometry.OutputVisibleBox.Height, 9);
        // Rotation and visible aspect ratio stay identical to the source.
        Assert.Equal(media[2] * scale, geometry.OutputMediaBox.Width, 9);
        Assert.Equal(media[3] * scale, geometry.OutputMediaBox.Height, 9);
    }

    [Fact]
    public void NegativeOriginBoxes_AreShiftedToZero()
    {
        double[] media = [-100, -50, 512, 742];
        double[] crop = [-20, -10, 500, 700];
        PageGeometry geometry = Valid(media, crop);
        double scale = Target / 520.0;

        Assert.Equal(new GeoRectangle(-20, -10, 500, 700), geometry.VisibleBox);
        Assert.Equal(scale, geometry.Transform.Scale, 12);
        Assert.Equal(-scale * -20, geometry.Transform.OffsetX, 12);
        Assert.Equal(-scale * -10, geometry.Transform.OffsetY, 12);
        Assert.Equal(0, geometry.Transform.ApplyX(-20), 12);
        Assert.Equal(0, geometry.Transform.ApplyY(-10), 12);
        ResizePdfFixtures.AssertClose(ExpectedRectangle(crop, -20, -10, scale), geometry.OutputCropBox.ToArray(), 1e-9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle(media, -20, -10, scale), geometry.OutputMediaBox.ToArray(), 1e-9);
        Assert.Equal(Target, geometry.DisplayWidth, 9);
    }

    [Fact]
    public void Transform_AppliesTheFormulaFromTheGuide()
    {
        PageGeometry geometry = Valid([10, 20, 110, 220], rotate: 90);
        double scale = Target / 200.0; // rotate 90 uses visible height
        var expected = new PageTransform(scale, -scale * 10, -scale * 20);

        Assert.Equal(expected, geometry.Transform);
        foreach ((double x, double y) in new[] { (10.0, 20.0), (60.0, 120.0), (110.0, 220.0), (-5.0, 0.0) })
        {
            GeoPoint point = geometry.Transform.Apply(x, y);
            Assert.Equal(scale * (x - 10), point.X, 12);
            Assert.Equal(scale * (y - 20), point.Y, 12);
        }
    }

    [Fact]
    public void OptionalBoxes_AreTransformedOnlyWhenPresent()
    {
        double[] media = [-100, -100, 512, 692];
        double[] crop = [0, 0, 400, 600];
        double[] trim = [10, 10, 390, 590];
        double[] bleed = [5, 5, 395, 595];
        double[] art = [20, 20, 380, 580];
        PageGeometry geometry = Valid(media, crop, trimBox: trim, bleedBox: bleed, artBox: art);
        double scale = Target / 400.0;

        ResizePdfFixtures.AssertClose(ExpectedRectangle(media, 0, 0, scale), geometry.OutputMediaBox.ToArray(), 1e-9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle(crop, 0, 0, scale), geometry.OutputCropBox.ToArray(), 1e-9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle(trim, 0, 0, scale), geometry.OutputTrimBox!.Value.ToArray(), 1e-9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle(bleed, 0, 0, scale), geometry.OutputBleedBox!.Value.ToArray(), 1e-9);
        ResizePdfFixtures.AssertClose(ExpectedRectangle(art, 0, 0, scale), geometry.OutputArtBox!.Value.ToArray(), 1e-9);

        PageGeometry withoutOptional = Valid(media, crop);
        Assert.Null(withoutOptional.TrimBox);
        Assert.Null(withoutOptional.BleedBox);
        Assert.Null(withoutOptional.ArtBox);
        Assert.Null(withoutOptional.OutputTrimBox);
        Assert.Null(withoutOptional.OutputBleedBox);
        Assert.Null(withoutOptional.OutputArtBox);
    }

    [Fact]
    public void OptionalBoxes_Malformed_AreRejected()
    {
        Assert.Equal(PageGeometryError.InvalidOptionalBox, Create([0, 0, 100, 100], trimBox: [0, 0, 50]).Error);
        Assert.Equal(PageGeometryError.InvalidOptionalBox, Create([0, 0, 100, 100], bleedBox: [0, 0, 50, double.NaN]).Error);
        Assert.Equal(PageGeometryError.InvalidOptionalBox, Create([0, 0, 100, 100], artBox: []).Error);
    }

    [Fact]
    public void UserUnit_ScalesDisplayWidthAndIsPreserved()
    {
        PageGeometry geometry = Valid([0, 0, 612, 792], userUnit: 2);
        double scale = Target / (612.0 * 2);

        Assert.Equal(2, geometry.UserUnit);
        Assert.Equal(scale, geometry.Scale, 12);
        Assert.Equal(Target, geometry.DisplayWidth, 9);
        Assert.Equal(792 * scale * 2, geometry.DisplayHeight, 9);
        Assert.Equal(Target, geometry.OutputVisibleBox.Width * geometry.UserUnit, 9);
        Assert.Equal(Target, geometry.SourceDisplayWidth * scale, 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void UserUnit_WithRotation_DisplayWidthIsTarget(int rotation)
    {
        PageGeometry geometry = Valid([0, 0, 612, 792], rotate: rotation, userUnit: 2);
        double displayedSourceWidth = (rotation is 0 or 180 ? 612.0 : 792.0) * 2;
        Assert.Equal(Target / displayedSourceWidth, geometry.Scale, 12);
        Assert.Equal(Target, geometry.DisplayWidth, 9);
        Assert.Equal(2, geometry.UserUnit);
        Assert.Equal(rotation, geometry.Rotation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void UserUnit_NonPositiveOrNonFinite_IsRejected(double userUnit)
    {
        PageGeometryResult result = Create([0, 0, 612, 792], userUnit: userUnit);
        Assert.Null(result.Geometry);
        Assert.Equal(PageGeometryError.InvalidUserUnit, result.Error);
    }

    [Fact]
    public void UserUnit_Missing_DefaultsToOne()
    {
        Assert.Equal(1, Valid([0, 0, 612, 792]).UserUnit);
    }

    [Fact]
    public void DimensionLimit_Boundaries()
    {
        PageGeometry atLimit = Valid([0, 0, 14400, 100]);
        Assert.Equal(Target, atLimit.OutputMediaBox.Width, 9);

        PageGeometry square = Valid([0, 0, 14400, 14400]);
        Assert.Equal(Target, square.DisplayWidth, 9);
        Assert.Equal(Target, square.DisplayHeight, 9);

        Assert.Equal(PageGeometryError.DimensionLimitExceeded, Create([0, 0, 14400.001, 100]).Error);
        Assert.Equal(PageGeometryError.DimensionLimitExceeded, Create([0, 0, 100, 14400.001]).Error);
        Assert.Equal(PageGeometryError.DimensionLimitExceeded, Create([0, 0, 1, 1e9]).Error);
        Assert.Equal(PageGeometryError.DimensionLimitExceeded, Create([0, 0, 7201, 100], userUnit: 2).Error);

        PageGeometry withinUserUnit = Valid([0, 0, 7200, 100], userUnit: 2);
        Assert.Equal(Target, withinUserUnit.DisplayWidth, 9);

        // Tall page: rotating 90 degrees fits the 14,400 pt limit after resize, rotating 0 does not.
        PageGeometry tallRotated = Valid([0, 0, 100, 14400], rotate: 90);
        Assert.Equal(Target, tallRotated.DisplayWidth, 9);
        Assert.Equal(14400, tallRotated.SourceDisplayWidth, 9);
        Assert.Equal(PageGeometryError.DimensionLimitExceeded, Create([0, 0, 100, 14400]).Error);
    }

    [Fact]
    public void DimensionLimit_AppliesToTransformedMediaBox()
    {
        // Visible box is small and valid, but the transformed MediaBox would be enormous.
        PageGeometryResult result = Create([0, 0, 1e9, 100], [0, 0, 100, 100]);
        Assert.Null(result.Geometry);
        Assert.Equal(PageGeometryError.DimensionLimitExceeded, result.Error);
    }

    [Fact]
    public void DestinationKind_ParsesFitNames()
    {
        Assert.Equal(DestinationKind.Xyz, PageTransform.ParseDestinationKind("/XYZ"));
        Assert.Equal(DestinationKind.Xyz, PageTransform.ParseDestinationKind("XYZ"));
        Assert.Equal(DestinationKind.Fit, PageTransform.ParseDestinationKind("/Fit"));
        Assert.Equal(DestinationKind.FitB, PageTransform.ParseDestinationKind("/FitB"));
        Assert.Equal(DestinationKind.FitH, PageTransform.ParseDestinationKind("/FitH"));
        Assert.Equal(DestinationKind.FitBH, PageTransform.ParseDestinationKind("/FitBH"));
        Assert.Equal(DestinationKind.FitV, PageTransform.ParseDestinationKind("/FitV"));
        Assert.Equal(DestinationKind.FitBV, PageTransform.ParseDestinationKind("/FitBV"));
        Assert.Equal(DestinationKind.FitR, PageTransform.ParseDestinationKind("/FitR"));
        Assert.Equal(DestinationKind.Unknown, PageTransform.ParseDestinationKind("/Nope"));
        Assert.Equal(DestinationKind.Unknown, PageTransform.ParseDestinationKind(null));
        Assert.Equal(DestinationKind.Unknown, PageTransform.ParseDestinationKind(string.Empty));
    }

    [Fact]
    public void Destination_Coordinates_AreTransformedPerFitKind()
    {
        var transform = new PageTransform(2, 100, 200);

        Assert.Equal(new double?[] { 120, 240, 1.5 }, transform.ApplyToDestination(DestinationKind.Xyz, new double?[] { 10, 20, 1.5 }));
        Assert.Equal(new double?[] { null, 240, null }, transform.ApplyToDestination(DestinationKind.Xyz, new double?[] { null, 20, null }));
        Assert.Equal(new double?[] { 120, 240, 160, 280 }, transform.ApplyToDestination(DestinationKind.FitR, new double?[] { 10, 20, 30, 40 }));
        Assert.Equal(new double?[] { 240 }, transform.ApplyToDestination(DestinationKind.FitH, new double?[] { 20 }));
        Assert.Equal(new double?[] { 240 }, transform.ApplyToDestination(DestinationKind.FitBH, new double?[] { 20 }));
        Assert.Equal(new double?[] { 120 }, transform.ApplyToDestination(DestinationKind.FitV, new double?[] { 10 }));
        Assert.Equal(new double?[] { 120 }, transform.ApplyToDestination(DestinationKind.FitBV, new double?[] { 10 }));
        Assert.Equal(new double?[] { 7, 8 }, transform.ApplyToDestination(DestinationKind.Fit, new double?[] { 7, 8 }));
        Assert.Equal(new double?[] { 7, 8 }, transform.ApplyToDestination(DestinationKind.FitB, new double?[] { 7, 8 }));
        Assert.Equal(new double?[] { 7, 8 }, transform.ApplyToDestination(DestinationKind.Unknown, new double?[] { 7, 8 }));
    }

    [Fact]
    public void RectangleAndPointHelpers_ApplyTheSameTransform()
    {
        var transform = new PageTransform(2, 100, 200);

        Assert.Equal([120, 240, 160, 280], transform.ApplyToRectangle([10, 20, 30, 40]));
        Assert.Equal([120, 240, 160, 280], transform.ApplyToRectangle([30, 40, 10, 20]));
        Assert.Equal([160, 280, 120, 240], transform.ApplyToPointList([30, 40, 10, 20]));
        Assert.Equal([120, 240], transform.ApplyToPointList([10, 20]));
        Assert.Throws<ArgumentException>(() => transform.ApplyToPointList([10, 20, 30]));
        Assert.Throws<ArgumentException>(() => transform.ApplyToRectangle([10, 20, 30]));
        Assert.Equal(120, transform.Apply(10, 20).X, 12);
        Assert.Equal(240, transform.Apply(10, 20).Y, 12);
        Assert.Equal(new GeoRectangle(120, 240, 160, 280), transform.Apply(new GeoRectangle(10, 20, 30, 40)));
    }

    [Fact]
    public void Geometry_IsIndependentBetweenPages()
    {
        PageGeometry first = Valid([0, 0, 612, 792]);
        PageGeometry second = Valid([0, 0, 100, 100], userUnit: 2);
        Assert.NotEqual(first.Transform, second.Transform);
        Assert.Equal(Target, first.DisplayWidth, 9);
        Assert.Equal(Target, second.DisplayWidth, 9);
        Assert.Equal(1, first.UserUnit);
        Assert.Equal(2, second.UserUnit);
    }
}
