using System.Buffers.Binary;
using System.Text;

using RanaPdfTool.Models;
using RanaPdfTool.Services;
using RanaPdfTool.Services.Imaging;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Metadata;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

using ImageMetadata = RanaPdfTool.Models.ImageMetadata;

namespace RanaPdfTool.Tests;

public class ImageServiceTests
{
    private readonly ImageService _service = new();

    // ---------------------------------------------------------------- InspectImage: orientation

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void InspectImage_ReadsExifOrientation_ForEveryJpegOrientation(ushort orientation)
    {
        using var temp = new TempDirectory();
        byte[] bytes = CreateJpeg(40, 30, image => image.Metadata.ExifProfile = Exif(orientation));
        string path = temp.WriteFile("photo.jpg", bytes);

        var metadata = _service.InspectImage(path);

        Assert.Equal(40, metadata.PixelWidth);
        Assert.Equal(30, metadata.PixelHeight);
        Assert.Equal(orientation, metadata.Orientation);
        Assert.Equal(orientation >= 5 ? 30 : 40, metadata.DisplayWidth);
        Assert.Equal(orientation >= 5 ? 40 : 30, metadata.DisplayHeight);
        Assert.Equal("jpg", metadata.Extension);
        Assert.False(metadata.HasAlphaMask);
        Assert.Null(metadata.Warning);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void InspectImage_ReadsExifOrientation_FromPngExifChunk(ushort orientation)
    {
        using var temp = new TempDirectory();
        byte[] bytes = CreateRgbaPng(40, 30, image => image.Metadata.ExifProfile = Exif(orientation));
        string path = temp.WriteFile("photo.png", bytes);

        var metadata = _service.InspectImage(path);

        Assert.Equal(40, metadata.PixelWidth);
        Assert.Equal(30, metadata.PixelHeight);
        Assert.Equal(orientation, metadata.Orientation);
        Assert.Equal(orientation >= 5 ? 30 : 40, metadata.DisplayWidth);
        Assert.Equal(orientation >= 5 ? 40 : 30, metadata.DisplayHeight);
        Assert.Equal("png", metadata.Extension);
        Assert.True(metadata.HasAlphaMask);
        Assert.Null(metadata.Warning);
    }

    [Fact]
    public void InspectImage_TreatsMissingAndIllegalOrientationAsOne()
    {
        using var temp = new TempDirectory();

        string plainJpeg = temp.WriteFile("plain.jpg", CreateJpeg(40, 30));
        string plainPng = temp.WriteFile("plain.png", CreateRgbaPng(40, 30));
        string illegalJpeg = temp.WriteFile("nine.jpg", CreateJpeg(40, 30, image => image.Metadata.ExifProfile = Exif(9)));
        string illegalPng = temp.WriteFile("nine.png", CreateRgbaPng(40, 30, image => image.Metadata.ExifProfile = Exif(9)));
        string zeroJpeg = temp.WriteFile("zero.jpg", CreateJpeg(40, 30, image => image.Metadata.ExifProfile = Exif(0)));

        Assert.Equal(1, _service.InspectImage(plainJpeg).Orientation);
        Assert.Equal(1, _service.InspectImage(plainPng).Orientation);
        Assert.Equal(1, _service.InspectImage(illegalJpeg).Orientation);
        Assert.Equal(1, _service.InspectImage(illegalPng).Orientation);
        Assert.Equal(1, _service.InspectImage(zeroJpeg).Orientation);
        Assert.Equal(40, _service.InspectImage(illegalJpeg).DisplayWidth);
        Assert.Equal(30, _service.InspectImage(illegalJpeg).DisplayHeight);
    }

    [Fact]
    public void InspectImage_ReadsHeaderOnly_WithoutDecodingPixels()
    {
        using var temp = new TempDirectory();

        byte[] png = CreateRgbaPng(40, 30, image =>
        {
            image.Metadata.ExifProfile = Exif(6);
            image.Metadata.HorizontalResolution = 300;
            image.Metadata.VerticalResolution = 300;
            image.Metadata.ResolutionUnits = PixelResolutionUnit.PixelsPerInch;
        });
        int idat = FindPngChunkOffset(png, "IDAT");
        Assert.True(idat > 0);
        byte[] pngHeaderOnly = png[..idat];
        string pngPath = temp.WriteFile("header-only.png", pngHeaderOnly);

        var pngMetadata = _service.InspectImage(pngPath);
        Assert.Equal(40, pngMetadata.PixelWidth);
        Assert.Equal(30, pngMetadata.PixelHeight);
        Assert.Equal(6, pngMetadata.Orientation);
        AssertDpi(11811 * 0.0254, pngMetadata.Dpi, 0.001);

        byte[] jpeg = CreateJpeg(40, 30, image =>
        {
            image.Metadata.ExifProfile = Exif(6);
            SetMetadataResolution(image, 300, 300, PixelResolutionUnit.PixelsPerInch);
        });
        int sos = FindMarker(jpeg, 0xDA);
        Assert.True(sos > 0);
        byte[] jpegHeaderOnly = jpeg[..sos];
        string jpegPath = temp.WriteFile("header-only.jpg", jpegHeaderOnly);

        var jpegMetadata = _service.InspectImage(jpegPath);
        Assert.Equal(40, jpegMetadata.PixelWidth);
        Assert.Equal(30, jpegMetadata.PixelHeight);
        Assert.Equal(6, jpegMetadata.Orientation);
        AssertDpi(300, jpegMetadata.Dpi);
    }

    // ---------------------------------------------------------------- InspectImage: DPI

    [Fact]
    public void InspectImage_ReadsJfifResolution_AndUsesXWhenYDiffers()
    {
        using var temp = new TempDirectory();
        string square = temp.WriteFile("jfif300.jpg", CreateJpeg(400, 300, image =>
        {
            SetMetadataResolution(image, 300, 300, PixelResolutionUnit.PixelsPerInch);
            image.Metadata.ExifProfile = Exif(6);
        }));
        string mismatched = temp.WriteFile("jfif-mismatch.jpg", CreateJpeg(400, 300, image => SetMetadataResolution(image, 300, 150, PixelResolutionUnit.PixelsPerInch)));

        var first = _service.InspectImage(square);
        AssertDpi(300, first.Dpi);
        Assert.Equal(400, first.PixelWidth);
        Assert.Equal(300, first.PixelHeight);
        Assert.Equal(6, first.Orientation);
        Assert.Equal(300, first.DisplayWidth);
        Assert.Equal(400, first.DisplayHeight);
        Assert.Equal(400L * 300L * 4L, first.BilledBytes);

        AssertDpi(300, _service.InspectImage(mismatched).Dpi);
    }

    [Fact]
    public void InspectImage_ReadsExifResolution_WhenJfifIsAbsent()
    {
        using var temp = new TempDirectory();
        byte[] bytes = CreateJpeg(400, 300, image =>
        {
            SetMetadataResolution(image, 300, 300, PixelResolutionUnit.PixelsPerInch);
            ConfigureExifResolution(image, 300, 300, unit: 2);
            image.Metadata.ExifProfile!.SetValue(ExifTag.Orientation, (ushort)6);
        });
        bytes = StripJpegApp0(bytes);
        string path = temp.WriteFile("exif300.jpg", bytes);

        var metadata = _service.InspectImage(path);

        AssertDpi(300, metadata.Dpi);
        Assert.Equal(6, metadata.Orientation);
        Assert.Equal(400, metadata.PixelWidth);
        Assert.Equal(300, metadata.PixelHeight);
    }

    [Fact]
    public void InspectImage_ConvertsExifCentimetreResolutionToDpi()
    {
        using var temp = new TempDirectory();
        byte[] bytes = CreateJpeg(400, 300, image =>
        {
            SetMetadataResolution(image, 100, 100, PixelResolutionUnit.PixelsPerCentimeter);
            ConfigureExifResolution(image, 100, 100, unit: 3);
        });
        bytes = StripJpegApp0(bytes);
        string path = temp.WriteFile("exif-cm.jpg", bytes);

        AssertDpi(254, _service.InspectImage(path).Dpi, 1e-6);
    }

    [Fact]
    public void InspectImage_FallsBackTo72_ForMissingOrInvalidJpegDensity()
    {
        using var temp = new TempDirectory();
        byte[] jfifOnly = CreateJpeg(400, 300, image => SetMetadataResolution(image, 300, 300, PixelResolutionUnit.PixelsPerInch));

        string noMetadata = temp.WriteFile("no-metadata.jpg", StripJpegApp0(jfifOnly));
        string zeroDensity = temp.WriteFile("zero-density.jpg", PatchJfif(jfifOnly, units: 1, xDensity: 0, yDensity: 0));
        string aspectRatioOnly = temp.WriteFile("aspect-only.jpg", PatchJfif(jfifOnly, units: 0, xDensity: 300, yDensity: 300));

        AssertDpi(72, _service.InspectImage(noMetadata).Dpi);
        AssertDpi(72, _service.InspectImage(zeroDensity).Dpi);
        AssertDpi(72, _service.InspectImage(aspectRatioOnly).Dpi);
    }

    [Fact]
    public void InspectImage_UsesValidExifResolution_WhenJfifDensityIsInvalid()
    {
        using var temp = new TempDirectory();
        byte[] withExif = CreateJpeg(400, 300, image =>
        {
            SetMetadataResolution(image, 300, 300, PixelResolutionUnit.PixelsPerInch);
            ConfigureExifResolution(image, 300, 300, unit: 2);
        });

        string zeroJfif = temp.WriteFile("zero-jfif-with-exif.jpg", PatchJfif(withExif, units: 1, xDensity: 0, yDensity: 0));
        string aspectJfif = temp.WriteFile("aspect-jfif-with-exif.jpg", PatchJfif(withExif, units: 0, xDensity: 300, yDensity: 300));

        AssertDpi(300, _service.InspectImage(zeroJfif).Dpi);
        AssertDpi(300, _service.InspectImage(aspectJfif).Dpi);
    }

    [Fact]
    public void InspectImage_ReadsPngPixelsPerMetreResolution_AndUsesXWhenYDiffers()
    {
        using var temp = new TempDirectory();
        byte[] png = CreateRgbaPng(400, 300);
        string square = temp.WriteFile("phys300.png", ReplacePngChunk(png, "pHYs", PhysData(11811, 11811, 1)));
        string mismatched = temp.WriteFile("phys-mismatch.png", ReplacePngChunk(png, "pHYs", PhysData(11811, 5905, 1)));

        var metadata = _service.InspectImage(square);
        AssertDpi(11811 * 0.0254, metadata.Dpi, 1e-9);
        Assert.Equal(400, metadata.PixelWidth);
        Assert.Equal(300, metadata.PixelHeight);
        AssertDpi(11811 * 0.0254, _service.InspectImage(mismatched).Dpi, 1e-9);
    }

    [Fact]
    public void InspectImage_FallsBackTo72_ForMissingOrInvalidPngPhys()
    {
        using var temp = new TempDirectory();
        byte[] png = CreateRgbaPng(400, 300);

        string noPhys = temp.WriteFile("no-phys.png", RemovePngChunk(png, "pHYs"));
        string unitZero = temp.WriteFile("unit-zero.png", ReplacePngChunk(png, "pHYs", PhysData(11811, 11811, 0)));
        string zeroX = temp.WriteFile("zero-x.png", ReplacePngChunk(png, "pHYs", PhysData(0, 11811, 1)));
        string unitOne = temp.WriteFile("unit-one.png", ReplacePngChunk(png, "pHYs", PhysData(11811, 11811, 1)));

        AssertDpi(72, _service.InspectImage(noPhys).Dpi);
        AssertDpi(72, _service.InspectImage(unitZero).Dpi);
        AssertDpi(72, _service.InspectImage(zeroX).Dpi);
        AssertDpi(11811 * 0.0254, _service.InspectImage(unitOne).Dpi, 1e-9);
    }

    // ---------------------------------------------------------------- InspectImage: alpha and extension

    [Fact]
    public void InspectImage_DetectsAlphaMask_FromPngColorTypeAndTransparencyChunk()
    {
        using var temp = new TempDirectory();

        string rgba = temp.WriteFile("rgba.png", CreateRgbaPng(20, 10));
        string rgb = temp.WriteFile("rgb.png", CreateRgbPng(20, 10, new Rgb24(10, 20, 30)));
        string rgbWithTrns = temp.WriteFile("rgb-trns.png",
            ReplacePngChunk(CreateRgbPng(20, 10, new Rgb24(10, 20, 30)), "tRNS", [0, 10, 0, 20, 0, 30]));
        string jpeg = temp.WriteFile("photo.jpg", CreateJpeg(20, 10));

        Assert.True(_service.InspectImage(rgba).HasAlphaMask);
        Assert.False(_service.InspectImage(rgb).HasAlphaMask);
        Assert.True(_service.InspectImage(rgbWithTrns).HasAlphaMask);
        Assert.False(_service.InspectImage(jpeg).HasAlphaMask);
    }

    [Fact]
    public void InspectImage_UsesDetectedFormat_NotFileNameExtension()
    {
        using var temp = new TempDirectory();
        string jpegNamedPng = temp.WriteFile("actually-jpeg.png", CreateJpeg(20, 10));
        string pngNamedJpg = temp.WriteFile("actually-png.jpg", CreateRgbaPng(20, 10));

        Assert.Equal("jpg", _service.InspectImage(jpegNamedPng).Extension);
        Assert.Equal("png", _service.InspectImage(pngNamedJpg).Extension);
    }

    // ---------------------------------------------------------------- DetectFormatExtension

    [Fact]
    public void DetectFormatExtension_ReturnsContentBasedExtensionOrNull()
    {
        using var gif = new Image<Rgba32>(Configuration.Default, 8, 8, new Rgba32(255, 0, 0, 255));
        using var gifStream = new MemoryStream();
        gif.Save(gifStream, new GifEncoder());

        using var bmp = new Image<Rgba32>(Configuration.Default, 8, 8, new Rgba32(0, 255, 0, 255));
        using var bmpStream = new MemoryStream();
        bmp.Save(bmpStream, new BmpEncoder());

        Assert.Equal("jpg", _service.DetectFormatExtension(CreateJpeg(16, 12)));
        Assert.Equal("png", _service.DetectFormatExtension(CreateRgbaPng(16, 12)));
        Assert.Equal("gif", _service.DetectFormatExtension(gifStream.ToArray()));
        Assert.Equal("bmp", _service.DetectFormatExtension(bmpStream.ToArray()));
        Assert.Null(_service.DetectFormatExtension([]));
        Assert.Null(_service.DetectFormatExtension([1, 2, 3, 4, 5, 6]));
        Assert.Null(_service.DetectFormatExtension(Encoding.ASCII.GetBytes("not an image at all")));
    }

    // ---------------------------------------------------------------- Alpha compositing formula

    [Fact]
    public void BlendChannel_MatchesStraightAlphaWhiteFormula_ForEveryValue()
    {
        for (int alpha = 0; alpha <= 255; alpha++)
        {
            for (int color = 0; color <= 255; color++)
            {
                double normalizedAlpha = alpha / 255.0;
                int expected = (int)Math.Round(
                    (normalizedAlpha * color) + ((1 - normalizedAlpha) * 255.0),
                    MidpointRounding.AwayFromZero);
                Assert.Equal(expected, AlphaCompositor.BlendChannel((byte)color, (byte)alpha));
            }
        }
    }

    [Fact]
    public void CompositeOnWhite_BlendsZeroHalfAndFullAlphaExactly()
    {
        using var image = new Image<Rgba32>(Configuration.Default, 3, 1);
        image[0, 0] = new Rgba32(200, 10, 30, 0);
        image[1, 0] = new Rgba32(10, 20, 200, 128);
        image[2, 0] = new Rgba32(30, 200, 20, 255);

        AlphaCompositor.CompositeOnWhite(image);

        Assert.Equal(new Rgba32(255, 255, 255, 255), image[0, 0]);
        Assert.Equal(new Rgba32(132, 137, 227, 255), image[1, 0]);
        Assert.Equal(new Rgba32(30, 200, 20, 255), image[2, 0]);
    }

    // ---------------------------------------------------------------- ConvertPngToJpeg

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void ConvertPngToJpeg_AppliesExifOrientation_ForEveryDirection(ushort orientation)
    {
        using var temp = new TempDirectory();
        const int WIDTH = 96;
        const int HEIGHT = 64;
        byte[] png = CreateRgbaPng(WIDTH, HEIGHT, image =>
        {
            PaintQuadrants(image);
            image.Metadata.ExifProfile = Exif(orientation);
        });
        string sourcePath = temp.WriteFile("oriented.png", png);

        using var output = new MemoryStream();
        _service.ConvertPngToJpeg(sourcePath, output, 100);
        byte[] jpegBytes = output.ToArray();

        Assert.Equal("jpg", _service.DetectFormatExtension(jpegBytes));
        using var decoded = Image.Load<Rgba32>(jpegBytes);
        Assert.Equal(orientation >= 5 ? HEIGHT : WIDTH, decoded.Width);
        Assert.Equal(orientation >= 5 ? WIDTH : HEIGHT, decoded.Height);

        (int X, int Y, Rgba32 Color)[] samples =
        [
            (24, 16, new Rgba32(255, 0, 0, 255)),
            (72, 16, new Rgba32(0, 255, 0, 255)),
            (24, 48, new Rgba32(0, 0, 255, 255)),
            (72, 48, new Rgba32(255, 255, 0, 255)),
        ];
        foreach ((int sourceX, int sourceY, var expected) in samples)
        {
            (int destX, int destY) = MapSourceToDisplay(orientation, WIDTH, HEIGHT, sourceX, sourceY);
            AssertPixelClose(expected, decoded[destX, destY], tolerance: 12);
        }

        AssertOrientationCleared(decoded);
    }

    [Fact]
    public void ConvertPngToJpeg_CompositesTransparencyOntoWhiteBackground()
    {
        using var temp = new TempDirectory();
        string sourcePath = temp.WriteFile("alpha.png", CreateAlphaStripePng());

        using var output = new MemoryStream();
        _service.ConvertPngToJpeg(sourcePath, output, 100);
        byte[] jpegBytes = output.ToArray();

        Assert.Equal("jpg", _service.DetectFormatExtension(jpegBytes));
        using var decoded = Image.Load<Rgba32>(jpegBytes);
        Assert.Equal(96, decoded.Width);
        Assert.Equal(32, decoded.Height);
        AssertPixelClose(new Rgba32(255, 255, 255, 255), decoded[16, 16], tolerance: 2);
        AssertPixelClose(new Rgba32(132, 137, 227, 255), decoded[48, 16], tolerance: 2);
        AssertPixelClose(new Rgba32(30, 200, 20, 255), decoded[80, 16], tolerance: 2);
    }

    [Fact]
    public void ConvertPngToJpeg_StripsOrientationFromOutputMetadata()
    {
        using var temp = new TempDirectory();
        byte[] png = CreateRgbaPng(96, 64, image => image.Metadata.ExifProfile = Exif(6));
        string sourcePath = temp.WriteFile("oriented.png", png);

        using var output = new MemoryStream();
        _service.ConvertPngToJpeg(sourcePath, output, 90);

        using var decoded = Image.Load<Rgba32>(output.ToArray());
        Assert.Equal(64, decoded.Width);
        Assert.Equal(96, decoded.Height);
        AssertOrientationCleared(decoded);
    }

    [Fact]
    public void ConvertPngToJpeg_RejectsQualityOutsideOneToHundred()
    {
        using var temp = new TempDirectory();
        string sourcePath = temp.WriteFile("plain.png", CreateRgbaPng(8, 8));

        _ = Assert.Throws<ArgumentOutOfRangeException>(() => _service.ConvertPngToJpeg(sourcePath, Stream.Null, 0));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => _service.ConvertPngToJpeg(sourcePath, Stream.Null, 101));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => _service.SaveBytesAsJpeg(File.ReadAllBytes(sourcePath), Stream.Null, 0));
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => _service.SaveBytesAsJpeg(File.ReadAllBytes(sourcePath), Stream.Null, 101));
    }

    // ---------------------------------------------------------------- SaveBytesAsJpeg

    [Fact]
    public void SaveBytesAsJpeg_CompositesTransparencyOntoWhite()
    {
        using var output = new MemoryStream();
        _service.SaveBytesAsJpeg(CreateAlphaStripePng(), output, 100);
        byte[] jpegBytes = output.ToArray();

        Assert.Equal("jpg", _service.DetectFormatExtension(jpegBytes));
        using var decoded = Image.Load<Rgba32>(jpegBytes);
        Assert.Equal(96, decoded.Width);
        Assert.Equal(32, decoded.Height);
        AssertPixelClose(new Rgba32(255, 255, 255, 255), decoded[16, 16], tolerance: 2);
        AssertPixelClose(new Rgba32(132, 137, 227, 255), decoded[48, 16], tolerance: 2);
        AssertPixelClose(new Rgba32(30, 200, 20, 255), decoded[80, 16], tolerance: 2);
    }

    [Fact]
    public void SaveBytesAsJpeg_ReEncodesJpegInputWithSameDimensions()
    {
        byte[] source = CreateJpeg(40, 30);

        using var output = new MemoryStream();
        _service.SaveBytesAsJpeg(source, output, 85);
        byte[] jpegBytes = output.ToArray();

        Assert.Equal("jpg", _service.DetectFormatExtension(jpegBytes));
        using var decoded = Image.Load<Rgba32>(jpegBytes);
        Assert.Equal(40, decoded.Width);
        Assert.Equal(30, decoded.Height);
    }

    [Fact]
    public void SaveBytesAsJpeg_DoesNotAutoOrientButClearsOrientationMetadata()
    {
        byte[] png = CreateRgbaPng(96, 64, image =>
        {
            PaintQuadrants(image);
            image.Metadata.ExifProfile = Exif(6);
        });

        using var output = new MemoryStream();
        _service.SaveBytesAsJpeg(png, output, 100);
        using var decoded = Image.Load<Rgba32>(output.ToArray());

        Assert.Equal(96, decoded.Width);
        Assert.Equal(64, decoded.Height);
        AssertOrientationCleared(decoded);
        AssertPixelClose(new Rgba32(255, 0, 0, 255), decoded[24, 16], tolerance: 12);
    }

    // ---------------------------------------------------------------- helpers: assertions

    private static void AssertDpi(double expected, double actual, double tolerance = 1e-9) => Assert.InRange(actual, expected - tolerance, expected + tolerance);

    private static void AssertPixelClose(Rgba32 expected, Rgba32 actual, int tolerance)
    {
        Assert.InRange(Math.Abs(expected.R - actual.R), 0, tolerance);
        Assert.InRange(Math.Abs(expected.G - actual.G), 0, tolerance);
        Assert.InRange(Math.Abs(expected.B - actual.B), 0, tolerance);
        Assert.InRange(Math.Abs(expected.A - actual.A), 0, tolerance);
    }

    private static void AssertOrientationCleared(Image image)
    {
        var profile = image.Metadata.ExifProfile;
        if (profile is not null && profile.TryGetValue(ExifTag.Orientation, out var value))
        {
            Assert.Equal((ushort)1, Convert.ToUInt16(value?.GetValue()));
        }
    }

    private static (int X, int Y) MapSourceToDisplay(int orientation, int width, int height, int x, int y) => orientation switch
    {
        1 => (x, y),
        2 => (width - 1 - x, y),
        3 => (width - 1 - x, height - 1 - y),
        4 => (x, height - 1 - y),
        5 => (y, x),
        6 => (height - 1 - y, x),
        7 => (height - 1 - y, width - 1 - x),
        8 => (y, width - 1 - x),
        _ => throw new ArgumentOutOfRangeException(nameof(orientation)),
    };

    // ---------------------------------------------------------------- helpers: fixtures

    private static ExifProfile Exif(ushort orientation)
    {
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Orientation, orientation);
        return exif;
    }

    private static void SetMetadataResolution(Image image, double horizontal, double vertical, PixelResolutionUnit unit)
    {
        image.Metadata.HorizontalResolution = horizontal;
        image.Metadata.VerticalResolution = vertical;
        image.Metadata.ResolutionUnits = unit;
    }

    private static void ConfigureExifResolution(Image image, uint x, uint y, ushort unit)
    {
        var profile = image.Metadata.ExifProfile ?? new ExifProfile();
        profile.SetValue(ExifTag.XResolution, new Rational(x));
        profile.SetValue(ExifTag.YResolution, new Rational(y));
        profile.SetValue(ExifTag.ResolutionUnit, unit);
        // ImageSharp 4.1.4 rejects assigning an empty ExifProfile; attach it after populating it.
        if (image.Metadata.ExifProfile is null)
            image.Metadata.ExifProfile = profile;
    }

    private static byte[] CreateJpeg(int width, int height, Action<Image<Rgba32>>? configure = null, int quality = 90)
    {
        using var image = new Image<Rgba32>(Configuration.Default, width, height, new Rgba32(100, 120, 140));
        configure?.Invoke(image);
        using var stream = new MemoryStream();
        image.Save(stream, new JpegEncoder { Quality = quality });
        return stream.ToArray();
    }

    private static byte[] CreateRgbaPng(int width, int height, Action<Image<Rgba32>>? configure = null)
    {
        using var image = new Image<Rgba32>(Configuration.Default, width, height);
        configure?.Invoke(image);
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    private static byte[] CreateAlphaStripePng(int width = 96, int height = 32) => CreateRgbaPng(width, height, image =>
                                                                                        {
                                                                                            int third = width / 3;
                                                                                            image.ProcessPixelRows(accessor =>
                                                                                            {
                                                                                                for (int y = 0; y < accessor.Height; y++)
                                                                                                {
                                                                                                    var row = accessor.GetRowSpan(y);
                                                                                                    for (int x = 0; x < row.Length; x++)
                                                                                                    {
                                                                                                        row[x] = x < third
                                                                                                            ? new Rgba32(200, 10, 30, 0)
                                                                                                            : x < third * 2
                                                                                                                ? new Rgba32(10, 20, 200, 128)
                                                                                                                : new Rgba32(30, 200, 20, 255);
                                                                                                    }
                                                                                                }
                                                                                            });
                                                                                        });

    private static byte[] CreateRgbPng(int width, int height, Rgb24 color)
    {
        using var image = new Image<Rgb24>(Configuration.Default, width, height, color);
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder { ColorType = PngColorType.Rgb });
        return stream.ToArray();
    }

    private static void PaintQuadrants(Image<Rgba32> image)
    {
        int halfWidth = image.Width / 2;
        int halfHeight = image.Height / 2;
        image.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    row[x] = x < halfWidth
                        ? (y < halfHeight ? new Rgba32(255, 0, 0, 255) : new Rgba32(0, 0, 255, 255))
                        : (y < halfHeight ? new Rgba32(0, 255, 0, 255) : new Rgba32(255, 255, 0, 255));
                }
            }
        });
    }

    // ---------------------------------------------------------------- helpers: JPEG byte surgery

    private static byte[] StripJpegApp0(byte[] jpeg)
    {
        if (jpeg.Length < 6 || jpeg[2] != 0xFF || jpeg[3] != 0xE0)
            return jpeg;
        int segmentLength = (jpeg[4] << 8) | jpeg[5];
        int total = 2 + segmentLength;
        byte[] result = new byte[jpeg.Length - total];
        Array.Copy(jpeg, 0, result, 0, 2);
        Array.Copy(jpeg, 2 + total, result, 2, jpeg.Length - 2 - total);
        return result;
    }

    private static byte[] PatchJfif(byte[] jpeg, int units, int xDensity, int yDensity)
    {
        byte[] result = (byte[])jpeg.Clone();
        Assert.True(result.Length > 18);
        Assert.Equal(0xFF, result[2]);
        Assert.Equal(0xE0, result[3]);
        Assert.Equal((byte)'J', result[6]);
        result[13] = (byte)units;
        result[14] = (byte)(xDensity >> 8);
        result[15] = (byte)xDensity;
        result[16] = (byte)(yDensity >> 8);
        result[17] = (byte)yDensity;
        return result;
    }

    private static int FindMarker(byte[] jpeg, byte marker)
    {
        for (int i = 2; i < jpeg.Length - 1; i++)
        {
            if (jpeg[i] == 0xFF && jpeg[i + 1] == marker)
                return i;
        }

        return -1;
    }

    // ---------------------------------------------------------------- helpers: PNG chunk surgery

    private static byte[] PhysData(uint x, uint y, byte unit)
    {
        byte[] data = new byte[9];
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(0, 4), x);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4, 4), y);
        data[8] = unit;
        return data;
    }

    private static int FindPngChunkOffset(byte[] png, string chunkType)
    {
        int offset = 8;
        while (offset + 8 <= png.Length)
        {
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            string type = Encoding.ASCII.GetString(png, offset + 4, 4);
            if (type == chunkType)
                return offset;
            offset += 12 + length;
        }

        return -1;
    }

    private static byte[] RemovePngChunk(byte[] png, string chunkType)
    {
        while (true)
        {
            int offset = FindPngChunkOffset(png, chunkType);
            if (offset < 0)
                return png;
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            int total = 12 + length;
            byte[] result = new byte[png.Length - total];
            Array.Copy(png, 0, result, 0, offset);
            Array.Copy(png, offset + total, result, offset, png.Length - offset - total);
            png = result;
        }
    }

    private static byte[] ReplacePngChunk(byte[] png, string chunkType, byte[] data)
    {
        byte[] without = RemovePngChunk(png, chunkType);
        int insertAt = FindPngChunkOffset(without, "IDAT");
        if (insertAt < 0)
            insertAt = without.Length;
        byte[] chunk = BuildPngChunk(chunkType, data);
        byte[] result = new byte[without.Length + chunk.Length];
        Array.Copy(without, 0, result, 0, insertAt);
        Array.Copy(chunk, 0, result, insertAt, chunk.Length);
        Array.Copy(without, insertAt, result, insertAt + chunk.Length, without.Length - insertAt);
        return result;
    }

    private static byte[] BuildPngChunk(string chunkType, byte[] data)
    {
        byte[] result = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(0, 4), (uint)data.Length);
        _ = Encoding.ASCII.GetBytes(chunkType, result.AsSpan(4, 4));
        data.CopyTo(result, 8);
        uint crc = ComputeCrc32(result.AsSpan(4, 8 + data.Length));
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(8 + data.Length, 4), crc);
        return result;
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    // ---------------------------------------------------------------- helpers: temp directory

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RanaPdfTool.Tests", Guid.NewGuid().ToString("N"));
            _ = Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string WriteFile(string fileName, byte[] bytes)
        {
            string path = System.IO.Path.Combine(Path, fileName);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                    Directory.Delete(Path, recursive: true);
            }
            catch
            {
                // Temporary test data; never fail a test because cleanup lost a race.
            }
        }
    }
}
