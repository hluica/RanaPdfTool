namespace RanaPdfTool.Geometry;

/// <summary>Classification of page geometry validation failures.</summary>
public enum PageGeometryError
{
    None = 0,
    InvalidMediaBox,
    InvalidCropBox,
    InvalidOptionalBox,
    InvalidRotation,
    InvalidUserUnit,
    EmptyVisibleBox,
    InvalidScale,
    DimensionLimitExceeded,
}

/// <summary>A point in PDF user space.</summary>
public readonly record struct GeoPoint(double X, double Y)
{
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y);
}

/// <summary>Axis-aligned rectangle using PDF coordinates. Corners are always normalized.</summary>
public readonly record struct GeoRectangle
{
    public GeoRectangle(double x1, double y1, double x2, double y2)
    {
        Left = Math.Min(x1, x2);
        Bottom = Math.Min(y1, y2);
        Right = Math.Max(x1, x2);
        Top = Math.Max(y1, y2);
    }

    public double Left { get; }

    public double Bottom { get; }

    public double Right { get; }

    public double Top { get; }

    public double Width => Right - Left;

    public double Height => Top - Bottom;

    public bool IsFinite => double.IsFinite(Left) && double.IsFinite(Bottom) && double.IsFinite(Right) && double.IsFinite(Top);

    public bool IsEmpty => !(Width > 0) || !(Height > 0);

    /// <summary>Creates a rectangle from exactly four finite numbers (x1, y1, x2, y2).</summary>
    public static bool TryCreate(IReadOnlyList<double>? values, out GeoRectangle rectangle)
    {
        rectangle = default;
        if (values is null || values.Count != 4)
            return false;

        double x1 = values[0];
        double y1 = values[1];
        double x2 = values[2];
        double y2 = values[3];
        if (!double.IsFinite(x1) || !double.IsFinite(y1) || !double.IsFinite(x2) || !double.IsFinite(y2))
            return false;

        rectangle = new GeoRectangle(x1, y1, x2, y2);
        return true;
    }

    /// <summary>Intersects two rectangles. Returns false when the intersection has no positive area.</summary>
    public bool TryIntersect(GeoRectangle other, out GeoRectangle intersection)
    {
        intersection = default;
        if (!IsFinite || !other.IsFinite)
            return false;

        double left = Math.Max(Left, other.Left);
        double bottom = Math.Max(Bottom, other.Bottom);
        double right = Math.Min(Right, other.Right);
        double top = Math.Min(Top, other.Top);
        if (!(right > left) || !(top > bottom))
            return false;

        intersection = new GeoRectangle(left, bottom, right, top);
        return true;
    }

    public double[] ToArray() => [Left, Bottom, Right, Top];
}

/// <summary>PDF destination kinds whose coordinates are affected by the page resize transform.</summary>
public enum DestinationKind
{
    Unknown = 0,
    Xyz,
    Fit,
    FitB,
    FitH,
    FitBH,
    FitV,
    FitBV,
    FitR,
}

/// <summary>
/// The affine transform T(x, y) = (Scale * x + OffsetX, Scale * y + OffsetY) that maps every page
/// into the 595.276 pt wide target page. It is pure math and holds no state beyond its coefficients.
/// </summary>
public readonly record struct PageTransform(double Scale, double OffsetX, double OffsetY)
{
    public static PageTransform Identity => new(1, 0, 0);

    public bool IsFinite => double.IsFinite(Scale) && double.IsFinite(OffsetX) && double.IsFinite(OffsetY);

    public double ApplyX(double x) => Scale * x + OffsetX;

    public double ApplyY(double y) => Scale * y + OffsetY;

    public GeoPoint Apply(double x, double y) => new(ApplyX(x), ApplyY(y));

    public GeoPoint Apply(GeoPoint point) => Apply(point.X, point.Y);

    public GeoRectangle Apply(GeoRectangle rectangle) => new(
        ApplyX(rectangle.Left),
        ApplyY(rectangle.Bottom),
        ApplyX(rectangle.Right),
        ApplyY(rectangle.Top));

    /// <summary>Transforms a four-number rectangle array and returns a normalized [left, bottom, right, top] copy.</summary>
    public double[] ApplyToRectangle(IReadOnlyList<double> rectangle)
    {
        ArgumentNullException.ThrowIfNull(rectangle);
        if (rectangle.Count != 4)
            throw new ArgumentException("A rectangle must contain exactly four numbers.", nameof(rectangle));

        double x1 = ApplyX(rectangle[0]);
        double y1 = ApplyY(rectangle[1]);
        double x2 = ApplyX(rectangle[2]);
        double y2 = ApplyY(rectangle[3]);
        return [Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2)];
    }

    /// <summary>
    /// Transforms a flat array of x/y coordinate pairs in order. Used for /QuadPoints, /L, /Vertices,
    /// /CL and each sub-array of /InkList. Point order is preserved because it is meaningful in PDF.
    /// </summary>
    public double[] ApplyToPointList(IReadOnlyList<double> coordinates)
    {
        ArgumentNullException.ThrowIfNull(coordinates);
        if (coordinates.Count % 2 != 0)
            throw new ArgumentException("A coordinate list must contain an even number of values.", nameof(coordinates));

        var result = new double[coordinates.Count];
        for (int i = 0; i < coordinates.Count; i += 2)
        {
            result[i] = ApplyX(coordinates[i]);
            result[i + 1] = ApplyY(coordinates[i + 1]);
        }

        return result;
    }

    /// <summary>Parses a PDF destination fit name such as <c>/XYZ</c> (with or without the leading slash).</summary>
    public static DestinationKind ParseDestinationKind(string? fitName)
    {
        if (string.IsNullOrEmpty(fitName))
            return DestinationKind.Unknown;

        ReadOnlySpan<char> name = fitName[0] == '/' ? fitName.AsSpan(1) : fitName.AsSpan();
        if (name.SequenceEqual("XYZ")) return DestinationKind.Xyz;
        if (name.SequenceEqual("FitR")) return DestinationKind.FitR;
        if (name.SequenceEqual("FitH")) return DestinationKind.FitH;
        if (name.SequenceEqual("FitBH")) return DestinationKind.FitBH;
        if (name.SequenceEqual("FitV")) return DestinationKind.FitV;
        if (name.SequenceEqual("FitBV")) return DestinationKind.FitBV;
        if (name.SequenceEqual("FitB")) return DestinationKind.FitB;
        if (name.SequenceEqual("Fit")) return DestinationKind.Fit;
        return DestinationKind.Unknown;
    }

    /// <summary>
    /// Transforms the coordinate operands of an explicit destination (the values following the fit type).
    /// Entries that are null are preserved. For /XYZ the operands are [left, top, zoom] and zoom is untouched;
    /// for /FitR [left, bottom, right, top]; for /FitH, /FitBH [top]; for /FitV, /FitBV [left].
    /// /Fit, /FitB and unknown kinds are returned unchanged.
    /// </summary>
    public double?[] ApplyToDestination(DestinationKind kind, IReadOnlyList<double?> operands)
    {
        ArgumentNullException.ThrowIfNull(operands);
        var result = new double?[operands.Count];
        for (int i = 0; i < operands.Count; i++)
            result[i] = operands[i];

        switch (kind)
        {
            case DestinationKind.Xyz:
                TransformX(result, 0);
                TransformY(result, 1);
                break;
            case DestinationKind.FitR:
                TransformX(result, 0);
                TransformY(result, 1);
                TransformX(result, 2);
                TransformY(result, 3);
                break;
            case DestinationKind.FitH:
            case DestinationKind.FitBH:
                TransformY(result, 0);
                break;
            case DestinationKind.FitV:
            case DestinationKind.FitBV:
                TransformX(result, 0);
                break;
            default:
                break;
        }

        return result;
    }

    private void TransformX(double?[] values, int index)
    {
        if (index < values.Length && values[index].HasValue)
            values[index] = ApplyX(values[index]!.Value);
    }

    private void TransformY(double?[] values, int index)
    {
        if (index < values.Length && values[index].HasValue)
            values[index] = ApplyY(values[index]!.Value);
    }
}

/// <summary>Raw page geometry inputs. Null means the PDF entry is absent; NaN means it is present but not numeric.</summary>
public sealed record PageGeometryInput
{
    public double[]? MediaBox { get; init; }

    public double[]? CropBox { get; init; }

    public double[]? TrimBox { get; init; }

    public double[]? BleedBox { get; init; }

    public double[]? ArtBox { get; init; }

    public double? Rotate { get; init; }

    public double? UserUnit { get; init; }
}

/// <summary>Result of validating page geometry.</summary>
public readonly record struct PageGeometryResult(PageGeometry? Geometry, PageGeometryError Error, string Message)
{
    public bool IsValid => Geometry is not null;
}

/// <summary>
/// Pure page geometry for the resize command. It validates the page boxes, rotation and UserUnit,
/// computes the scale and transform T defined in UPDATE_GUIDE.md 3.10, and transforms boxes and
/// destination coordinates. It performs no IO and holds no static mutable state.
/// </summary>
public sealed class PageGeometry
{
    /// <summary>Target display width of every resized page in points (A4 width).</summary>
    public const double TargetPageWidth = 595.276;

    /// <summary>Maximum allowed page dimension in points (14,400 pt = 200 inches).</summary>
    public const double MaxPageDimension = 14400.0;

    /// <summary>Normalized rotation: 0, 90, 180 or 270.</summary>
    public int Rotation { get; private init; }

    public double UserUnit { get; private init; }

    public PageTransform Transform { get; private init; }

    public double Scale => Transform.Scale;

    /// <summary>Source MediaBox (as read from the effective page attribute).</summary>
    public GeoRectangle MediaBox { get; private init; }

    /// <summary>Effective source CropBox (MediaBox when the PDF has no CropBox).</summary>
    public GeoRectangle CropBox { get; private init; }

    /// <summary>True when the PDF defines a CropBox (directly or through inheritance).</summary>
    public bool HasCropBox { get; private init; }

    /// <summary>Visible source region: CropBox intersected with MediaBox.</summary>
    public GeoRectangle VisibleBox { get; private init; }

    public GeoRectangle? TrimBox { get; private init; }

    public GeoRectangle? BleedBox { get; private init; }

    public GeoRectangle? ArtBox { get; private init; }

    public GeoRectangle OutputMediaBox { get; private init; }

    public GeoRectangle OutputCropBox { get; private init; }

    public GeoRectangle OutputVisibleBox { get; private init; }

    public GeoRectangle? OutputTrimBox { get; private init; }

    public GeoRectangle? OutputBleedBox { get; private init; }

    public GeoRectangle? OutputArtBox { get; private init; }

    /// <summary>Displayed visible width after resize (before rotation applied by the viewer) in points.</summary>
    public double DisplayWidth => (Rotation is 0 or 180 ? OutputVisibleBox.Width : OutputVisibleBox.Height) * UserUnit;

    /// <summary>Displayed visible height after resize in points.</summary>
    public double DisplayHeight => (Rotation is 0 or 180 ? OutputVisibleBox.Height : OutputVisibleBox.Width) * UserUnit;

    /// <summary>Displayed visible width of the source page in points (UserUnit applied).</summary>
    public double SourceDisplayWidth => (Rotation is 0 or 180 ? VisibleBox.Width : VisibleBox.Height) * UserUnit;

    /// <summary>Displayed visible height of the source page in points (UserUnit applied).</summary>
    public double SourceDisplayHeight => (Rotation is 0 or 180 ? VisibleBox.Height : VisibleBox.Width) * UserUnit;

    /// <summary>Normalizes a raw /Rotate value to 0/90/180/270 when it is finite and a multiple of 90.</summary>
    public static bool TryNormalizeRotation(double rawRotation, out int normalizedRotation)
    {
        normalizedRotation = 0;
        if (!double.IsFinite(rawRotation))
            return false;

        double remainder = rawRotation % 360.0;
        double quarters = remainder / 90.0;
        double rounded = Math.Round(quarters);
        if (Math.Abs(quarters - rounded) > 1e-9)
            return false;

        int quarter = (((int)rounded % 4) + 4) % 4;
        normalizedRotation = quarter * 90;
        return true;
    }

    /// <summary>Validates and computes the geometry for one page.</summary>
    public static PageGeometryResult Create(PageGeometryInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!GeoRectangle.TryCreate(input.MediaBox, out GeoRectangle mediaBox) || mediaBox.IsEmpty)
            return Fail(PageGeometryError.InvalidMediaBox, "The page MediaBox is missing or invalid.");

        bool hasCropBox = input.CropBox is not null;
        GeoRectangle cropBox;
        if (!hasCropBox)
        {
            cropBox = mediaBox;
        }
        else if (!GeoRectangle.TryCreate(input.CropBox, out cropBox))
        {
            return Fail(PageGeometryError.InvalidCropBox, "The page CropBox is invalid.");
        }

        GeoRectangle? trimBox = null;
        if (input.TrimBox is not null)
        {
            if (!GeoRectangle.TryCreate(input.TrimBox, out GeoRectangle value))
                return Fail(PageGeometryError.InvalidOptionalBox, "The page TrimBox is invalid.");
            trimBox = value;
        }

        GeoRectangle? bleedBox = null;
        if (input.BleedBox is not null)
        {
            if (!GeoRectangle.TryCreate(input.BleedBox, out GeoRectangle value))
                return Fail(PageGeometryError.InvalidOptionalBox, "The page BleedBox is invalid.");
            bleedBox = value;
        }

        GeoRectangle? artBox = null;
        if (input.ArtBox is not null)
        {
            if (!GeoRectangle.TryCreate(input.ArtBox, out GeoRectangle value))
                return Fail(PageGeometryError.InvalidOptionalBox, "The page ArtBox is invalid.");
            artBox = value;
        }

        int rotation;
        if (input.Rotate is null)
        {
            rotation = 0;
        }
        else if (!TryNormalizeRotation(input.Rotate.Value, out rotation))
        {
            return Fail(PageGeometryError.InvalidRotation, "The page Rotate value is invalid; it must be a multiple of 90 degrees.");
        }

        double userUnit = 1.0;
        if (input.UserUnit is not null)
        {
            userUnit = input.UserUnit.Value;
            if (!double.IsFinite(userUnit) || userUnit <= 0)
                return Fail(PageGeometryError.InvalidUserUnit, "The page UserUnit value is invalid; it must be a finite positive number.");
        }

        if (!cropBox.TryIntersect(mediaBox, out GeoRectangle visibleBox) || visibleBox.IsEmpty || !visibleBox.IsFinite)
            return Fail(PageGeometryError.EmptyVisibleBox, "The visible page area (CropBox intersected with MediaBox) is empty or invalid.");

        // Pre-transform dimensions (visible box, UserUnit applied) must not exceed the limit.
        if (visibleBox.Width * userUnit > MaxPageDimension || visibleBox.Height * userUnit > MaxPageDimension)
            return Fail(PageGeometryError.DimensionLimitExceeded, "The visible page dimensions exceed the 14,400 pt limit.");

        double displayedWidth = (rotation is 0 or 180 ? visibleBox.Width : visibleBox.Height) * userUnit;
        double scale = TargetPageWidth / displayedWidth;
        if (!double.IsFinite(scale) || scale <= 0)
            return Fail(PageGeometryError.InvalidScale, "The page scale could not be computed.");

        var transform = new PageTransform(scale, -scale * visibleBox.Left, -scale * visibleBox.Bottom);
        if (!transform.IsFinite)
            return Fail(PageGeometryError.InvalidScale, "The page transform is not finite.");

        GeoRectangle outputMediaBox = transform.Apply(mediaBox);
        GeoRectangle outputCropBox = transform.Apply(cropBox);
        GeoRectangle outputVisibleBox = transform.Apply(visibleBox);
        GeoRectangle? outputTrimBox = trimBox.HasValue ? transform.Apply(trimBox.Value) : null;
        GeoRectangle? outputBleedBox = bleedBox.HasValue ? transform.Apply(bleedBox.Value) : null;
        GeoRectangle? outputArtBox = artBox.HasValue ? transform.Apply(artBox.Value) : null;

        if (!outputMediaBox.IsFinite || !outputCropBox.IsFinite || !outputVisibleBox.IsFinite
            || (outputTrimBox.HasValue && !outputTrimBox.Value.IsFinite)
            || (outputBleedBox.HasValue && !outputBleedBox.Value.IsFinite)
            || (outputArtBox.HasValue && !outputArtBox.Value.IsFinite))
        {
            return Fail(PageGeometryError.InvalidScale, "The transformed page boxes are not finite.");
        }

        // Post-transform page dimensions (MediaBox, UserUnit applied) must not exceed the limit.
        if (outputMediaBox.Width * userUnit > MaxPageDimension || outputMediaBox.Height * userUnit > MaxPageDimension)
            return Fail(PageGeometryError.DimensionLimitExceeded, "The transformed page dimensions exceed the 14,400 pt limit.");

        return new PageGeometryResult(
            new PageGeometry
            {
                Rotation = rotation,
                UserUnit = userUnit,
                Transform = transform,
                MediaBox = mediaBox,
                CropBox = cropBox,
                HasCropBox = hasCropBox,
                VisibleBox = visibleBox,
                TrimBox = trimBox,
                BleedBox = bleedBox,
                ArtBox = artBox,
                OutputMediaBox = outputMediaBox,
                OutputCropBox = outputCropBox,
                OutputVisibleBox = outputVisibleBox,
                OutputTrimBox = outputTrimBox,
                OutputBleedBox = outputBleedBox,
                OutputArtBox = outputArtBox,
            },
            PageGeometryError.None,
            string.Empty);
    }

    private static PageGeometryResult Fail(PageGeometryError error, string message) => new(null, error, message);
}
