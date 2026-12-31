using System.Text;

using iText.Kernel.Pdf;

using RanaPdfTool.Errors;
using RanaPdfTool.Models;
using RanaPdfTool.Services;

using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp;

namespace RanaPdfTool.Tests;

public sealed class ExtractionTests
{
    private static Task<ExtractResult> RunAsync(
        string pdfPath,
        string stagingDirectory,
        bool raw = false,
        int quality = 90,
        string? password = null,
        CancellationToken cancellationToken = default)
        => new PdfImageExtractor().ExtractAsync(
            pdfPath,
            stagingDirectory,
            new ExtractServiceOptions(quality, raw, password),
            null,
            cancellationToken);

    private static byte[] RgbSamples(params (byte R, byte G, byte B)[] pixels)
    {
        var data = new byte[pixels.Length * 3];
        for (int i = 0; i < pixels.Length; i++)
        {
            data[i * 3] = pixels[i].R;
            data[i * 3 + 1] = pixels[i].G;
            data[i * 3 + 2] = pixels[i].B;
        }

        return data;
    }

    private static byte[] QuadrantRgb(int size, (byte R, byte G, byte B) topLeft, (byte R, byte G, byte B) topRight, (byte R, byte G, byte B) bottomLeft, (byte R, byte G, byte B) bottomRight)
    {
        var data = new byte[size * size * 3];
        int half = size / 2;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                var pixel = y < half ? (x < half ? topLeft : topRight) : (x < half ? bottomLeft : bottomRight);
                int offset = (y * size + x) * 3;
                data[offset] = pixel.R;
                data[offset + 1] = pixel.G;
                data[offset + 2] = pixel.B;
            }
        }

        return data;
    }

    private static byte[] QuadrantGray(int size, byte topLeft, byte topRight, byte bottomLeft, byte bottomRight)
    {
        var data = new byte[size * size];
        int half = size / 2;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
                data[y * size + x] = y < half ? (x < half ? topLeft : topRight) : (x < half ? bottomLeft : bottomRight);
        }

        return data;
    }

    private static byte[] RawImagePdf(string path, byte[] samples, int width, int height, double[]? decode = null, string colorSpaceName = "DeviceRGB")
    {
        using var document = new PdfDocument(new PdfWriter(path));
        PdfPage page = document.AddNewPage();
        PdfName colorSpace = colorSpaceName switch
        {
            "Gray" => PdfName.DeviceGray,
            "CMYK" => PdfName.DeviceCMYK,
            _ => PdfName.DeviceRGB
        };
        ExtractionTestSupport.AddRawImage(document, page, "Im1", samples, colorSpace, width, height, decode: decode);
        ExtractionTestSupport.SetContent(page, "/Im1 Do\n");
        return samples;
    }

    [Fact]
    public async Task Raw_mode_writes_png_and_default_mode_writes_jpeg()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("input.pdf");
        byte[] samples = QuadrantRgb(16, (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0));
        RawImagePdf(pdf, samples, 16, 16);

        string rawStaging = temp.Combine("raw");
        ExtractResult rawResult = await RunAsync(pdf, rawStaging, raw: true);
        Assert.Equal(1, rawResult.PageCount);
        Assert.Equal(1, rawResult.ExtractedCount);
        Assert.Empty(rawResult.Failures);
        Assert.Equal(["page_1_img_1.png"], ExtractionTestSupport.FileNames(rawResult));
        Rgba32 rawRed = ExtractionTestSupport.ReadPixel(rawResult.Files[0].StagedPath, 4, 4);
        Assert.Equal((255, 0, 0), (rawRed.R, rawRed.G, rawRed.B));
        Rgba32 rawGreen = ExtractionTestSupport.ReadPixel(rawResult.Files[0].StagedPath, 12, 4);
        Assert.Equal((0, 255, 0), (rawGreen.R, rawGreen.G, rawGreen.B));

        string jpegStaging = temp.Combine("jpeg");
        ExtractResult jpegResult = await RunAsync(pdf, jpegStaging, raw: false);
        Assert.Equal(1, jpegResult.ExtractedCount);
        Assert.Equal(["page_1_img_1.jpg"], ExtractionTestSupport.FileNames(jpegResult));
        Rgba32 red = ExtractionTestSupport.ReadPixel(jpegResult.Files[0].StagedPath, 4, 4);
        ExtractionTestSupport.AssertPixelNear(red, 255, 0, 0, tolerance: 25);
        Rgba32 green = ExtractionTestSupport.ReadPixel(jpegResult.Files[0].StagedPath, 12, 4);
        ExtractionTestSupport.AssertPixelNear(green, 0, 255, 0, tolerance: 25);
    }

    [Fact]
    public async Task Dct_with_identity_decode_keeps_original_jpeg_bytes_in_both_modes()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("input.pdf");
        byte[] jpeg = ExtractionTestSupport.CreateJpegBytes(16, 16, (x, y) => new Rgb24((byte)(x * 16), (byte)(y * 16), 64));
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            string name = ExtractionTestSupport.AddJpegResource(document, page, jpeg);
            ExtractionTestSupport.SetContent(page, "/" + name + " Do\n");
        }

        ExtractResult rawResult = await RunAsync(pdf, temp.Combine("raw"), raw: true);
        ExtractResult defaultResult = await RunAsync(pdf, temp.Combine("default"), raw: false);
        Assert.Equal(["page_1_img_1.jpg"], ExtractionTestSupport.FileNames(rawResult));
        Assert.Equal(["page_1_img_1.jpg"], ExtractionTestSupport.FileNames(defaultResult));
        Assert.Equal(jpeg, await File.ReadAllBytesAsync(rawResult.Files[0].StagedPath));
        Assert.Equal(jpeg, await File.ReadAllBytesAsync(defaultResult.Files[0].StagedPath));
    }

    [Fact]
    public async Task Non_identity_decode_inverts_rgb_samples_and_outputs_png_in_raw_mode()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("input.pdf");
        byte[] samples = QuadrantRgb(16, (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0));
        RawImagePdf(pdf, samples, 16, 16, decode: [1, 0, 1, 0, 1, 0]);

        ExtractResult rawResult = await RunAsync(pdf, temp.Combine("raw"), raw: true);
        Assert.Equal(["page_1_img_1.png"], ExtractionTestSupport.FileNames(rawResult));
        string png = rawResult.Files[0].StagedPath;
        Assert.Equal((0, 255, 255), (ExtractionTestSupport.ReadPixel(png, 4, 4).R, ExtractionTestSupport.ReadPixel(png, 4, 4).G, ExtractionTestSupport.ReadPixel(png, 4, 4).B));
        Assert.Equal((255, 0, 255), (ExtractionTestSupport.ReadPixel(png, 12, 4).R, ExtractionTestSupport.ReadPixel(png, 12, 4).G, ExtractionTestSupport.ReadPixel(png, 12, 4).B));
        Assert.Equal((255, 255, 0), (ExtractionTestSupport.ReadPixel(png, 4, 12).R, ExtractionTestSupport.ReadPixel(png, 4, 12).G, ExtractionTestSupport.ReadPixel(png, 4, 12).B));
        Assert.Equal((0, 0, 255), (ExtractionTestSupport.ReadPixel(png, 12, 12).R, ExtractionTestSupport.ReadPixel(png, 12, 12).G, ExtractionTestSupport.ReadPixel(png, 12, 12).B));

        ExtractResult jpegResult = await RunAsync(pdf, temp.Combine("jpeg"), raw: false);
        Assert.Equal(["page_1_img_1.jpg"], ExtractionTestSupport.FileNames(jpegResult));
        ExtractionTestSupport.AssertPixelNear(ExtractionTestSupport.ReadPixel(jpegResult.Files[0].StagedPath, 4, 4), 0, 255, 255, tolerance: 25);
    }

    [Fact]
    public async Task Dct_non_identity_decode_is_applied_exactly_once()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("inverted-dct.pdf");
        byte[] jpeg = ExtractionTestSupport.CreateJpegBytes(32, 32, (x, y) =>
            (x < 16, y < 16) switch
            {
                (true, true) => new Rgb24(240, 30, 60),
                (false, true) => new Rgb24(20, 230, 50),
                (true, false) => new Rgb24(30, 40, 220),
                _ => new Rgb24(220, 210, 30)
            }, quality: 100);
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            string name = ExtractionTestSupport.AddJpegResource(document, page, jpeg);
            PdfStream stream = page.GetResources().GetResource(PdfName.XObject).GetAsStream(new PdfName(name));
            stream.Put(PdfName.Decode, new PdfArray(new double[] { 1, 0, 1, 0, 1, 0 }));
            ExtractionTestSupport.SetContent(page, $"/{name} Do\n");
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("out"), raw: true);
        Assert.Equal(["page_1_img_1.png"], ExtractionTestSupport.FileNames(result));

        string sourcePath = temp.Combine("source.jpg");
        await File.WriteAllBytesAsync(sourcePath, jpeg);
        using Image<Rgb24> source = Image.Load<Rgb24>(sourcePath);
        using Image<Rgba32> output = ExtractionTestSupport.Load(result.Files[0].StagedPath);
        foreach ((int x, int y) in new[] { (8, 8), (24, 8), (8, 24), (24, 24) })
        {
            Rgb24 original = source[x, y];
            Rgba32 actual = output[x, y];
            ExtractionTestSupport.AssertPixelNear(actual, 255 - original.R, 255 - original.G, 255 - original.B, tolerance: 3);
        }
    }

    [Fact]
    public async Task Non_identity_decode_is_applied_to_cmyk_and_indexed_images()
    {
        using var temp = new TemporaryDirectory();
        string cmykPdf = temp.Combine("cmyk.pdf");
        byte[] cmyk = [0, 255, 255, 255, 255, 0, 255, 255, 255, 255, 0, 255, 0, 0, 0, 255];
        RawImagePdf(cmykPdf, cmyk, 2, 2, decode: [1, 0, 1, 0, 1, 0, 1, 0], colorSpaceName: "CMYK");
        ExtractResult cmykResult = await RunAsync(cmykPdf, temp.Combine("cmyk"), raw: true);
        Assert.Equal(["page_1_img_1.png"], ExtractionTestSupport.FileNames(cmykResult));
        string cmykPng = cmykResult.Files[0].StagedPath;
        Assert.Equal((0, 255, 255), (ExtractionTestSupport.ReadPixel(cmykPng, 0, 0).R, ExtractionTestSupport.ReadPixel(cmykPng, 0, 0).G, ExtractionTestSupport.ReadPixel(cmykPng, 0, 0).B));
        Assert.Equal((255, 0, 255), (ExtractionTestSupport.ReadPixel(cmykPng, 1, 0).R, ExtractionTestSupport.ReadPixel(cmykPng, 1, 0).G, ExtractionTestSupport.ReadPixel(cmykPng, 1, 0).B));
        Assert.Equal((255, 255, 0), (ExtractionTestSupport.ReadPixel(cmykPng, 0, 1).R, ExtractionTestSupport.ReadPixel(cmykPng, 0, 1).G, ExtractionTestSupport.ReadPixel(cmykPng, 0, 1).B));
        Assert.Equal((0, 0, 0), (ExtractionTestSupport.ReadPixel(cmykPng, 1, 1).R, ExtractionTestSupport.ReadPixel(cmykPng, 1, 1).G, ExtractionTestSupport.ReadPixel(cmykPng, 1, 1).B));

        string indexedPdf = temp.Combine("indexed.pdf");
        using (var document = new PdfDocument(new PdfWriter(indexedPdf)))
        {
            PdfPage page = document.AddNewPage();
            var palette = new PdfArray();
            palette.Add(PdfName.Indexed);
            palette.Add(PdfName.DeviceRGB);
            palette.Add(new PdfNumber(1));
            palette.Add(new PdfString(new byte[] { 255, 0, 0, 0, 255, 0 }));
            ExtractionTestSupport.AddRawImage(document, page, "Im1", [0, 255, 255, 0], palette, 2, 2, decode: [1, 0]);
            ExtractionTestSupport.SetContent(page, "/Im1 Do\n");
        }

        ExtractResult indexedResult = await RunAsync(indexedPdf, temp.Combine("indexed"), raw: true);
        Assert.Equal(["page_1_img_1.png"], ExtractionTestSupport.FileNames(indexedResult));
        string indexedPng = indexedResult.Files[0].StagedPath;
        Assert.Equal((0, 255, 0), (ExtractionTestSupport.ReadPixel(indexedPng, 0, 0).R, ExtractionTestSupport.ReadPixel(indexedPng, 0, 0).G, ExtractionTestSupport.ReadPixel(indexedPng, 0, 0).B));
        Assert.Equal((255, 0, 0), (ExtractionTestSupport.ReadPixel(indexedPng, 1, 0).R, ExtractionTestSupport.ReadPixel(indexedPng, 1, 0).G, ExtractionTestSupport.ReadPixel(indexedPng, 1, 0).B));
    }

    [Fact]
    public async Task Color_key_mask_removes_keys_in_raw_png_and_white_composites_in_default_jpeg()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("input.pdf");
        const int size = 16;
        byte[] samples = QuadrantRgb(size, (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0));
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            PdfStream stream = ExtractionTestSupport.AddRawImage(document, page, "Im1", samples, PdfName.DeviceRGB, size, size);
            stream.Put(PdfName.Mask, new PdfArray(new double[] { 200, 255, 0, 30, 0, 30 }));
            ExtractionTestSupport.SetContent(page, "/Im1 Do\n");
        }

        ExtractResult rawResult = await RunAsync(pdf, temp.Combine("raw"), raw: true);
        string rawPng = rawResult.Files[0].StagedPath;
        Assert.Equal((byte)0, ExtractionTestSupport.ReadPixel(rawPng, 4, 4).A);
        Assert.Equal((byte)255, ExtractionTestSupport.ReadPixel(rawPng, 12, 4).A);
        Assert.Equal((byte)255, ExtractionTestSupport.ReadPixel(rawPng, 4, 12).A);
        Assert.Equal((byte)255, ExtractionTestSupport.ReadPixel(rawPng, 12, 12).A);

        ExtractResult jpegResult = await RunAsync(pdf, temp.Combine("jpeg"), raw: false);
        string jpegPath = jpegResult.Files[0].StagedPath;
        ExtractionTestSupport.AssertPixelNear(ExtractionTestSupport.ReadPixel(jpegPath, 4, 4), 255, 255, 255, tolerance: 5);
        ExtractionTestSupport.AssertPixelNear(ExtractionTestSupport.ReadPixel(jpegPath, 12, 4), 0, 255, 0, tolerance: 25);
    }

    [Fact]
    public async Task Stencil_mask_makes_zero_samples_opaque_and_one_samples_transparent()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("input.pdf");
        const int size = 16;
        byte[] samples = QuadrantRgb(size, (200, 100, 50), (200, 100, 50), (200, 100, 50), (200, 100, 50));
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            PdfStream baseStream = ExtractionTestSupport.AddRawImage(document, page, "Im1", samples, PdfName.DeviceRGB, size, size);
            byte[] maskBytes = new byte[2 * size];
            for (int y = 0; y < size; y++)
            {
                maskBytes[y * 2] = 0xFF;
                maskBytes[y * 2 + 1] = 0x00;
            }

            PdfStream mask = ExtractionTestSupport.CreateStencilMask(document, maskBytes, size, size);
            baseStream.Put(PdfName.Mask, mask.GetIndirectReference());
            ExtractionTestSupport.SetContent(page, "/Im1 Do\n");
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("raw"), raw: true);
        Assert.Equal(["page_1_img_1.png"], ExtractionTestSupport.FileNames(result));
        string png = result.Files[0].StagedPath;
        Assert.Equal((byte)0, ExtractionTestSupport.ReadPixel(png, 4, 4).A);
        Assert.Equal((byte)255, ExtractionTestSupport.ReadPixel(png, 12, 4).A);
    }

    [Fact]
    public async Task Soft_mask_alpha_is_preserved_in_raw_png_and_white_composited_in_default_jpeg()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("input.pdf");
        const int size = 16;
        byte[] samples = QuadrantRgb(size, (200, 100, 50), (200, 100, 50), (200, 100, 50), (200, 100, 50));
        byte[] gray = QuadrantGray(size, 0, 85, 170, 255);
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            PdfStream baseStream = ExtractionTestSupport.AddRawImage(document, page, "Im1", samples, PdfName.DeviceRGB, size, size);
            PdfStream mask = ExtractionTestSupport.CreateImageStream(document, gray, PdfName.DeviceGray, size, size);
            baseStream.Put(PdfName.SMask, mask.GetIndirectReference());
            ExtractionTestSupport.SetContent(page, "/Im1 Do\n");
        }

        ExtractResult rawResult = await RunAsync(pdf, temp.Combine("raw"), raw: true);
        Assert.Equal(["page_1_img_1.png"], ExtractionTestSupport.FileNames(rawResult));
        string rawPng = rawResult.Files[0].StagedPath;
        Rgba32 topLeft = ExtractionTestSupport.ReadPixel(rawPng, 4, 4);
        Rgba32 topRight = ExtractionTestSupport.ReadPixel(rawPng, 12, 4);
        Rgba32 bottomLeft = ExtractionTestSupport.ReadPixel(rawPng, 4, 12);
        Rgba32 bottomRight = ExtractionTestSupport.ReadPixel(rawPng, 12, 12);
        Assert.Equal((200, 100, 50, 0), (topLeft.R, topLeft.G, topLeft.B, topLeft.A));
        Assert.Equal((200, 100, 50, 85), (topRight.R, topRight.G, topRight.B, topRight.A));
        Assert.Equal((200, 100, 50, 170), (bottomLeft.R, bottomLeft.G, bottomLeft.B, bottomLeft.A));
        Assert.Equal((200, 100, 50, 255), (bottomRight.R, bottomRight.G, bottomRight.B, bottomRight.A));

        ExtractResult jpegResult = await RunAsync(pdf, temp.Combine("jpeg"), raw: false);
        string jpegPath = jpegResult.Files[0].StagedPath;
        (byte R, byte G, byte B) opaque = ExtractionTestSupport.ExpectedWhiteComposite(200, 100, 50, 0);
        (byte R, byte G, byte B) mixed = ExtractionTestSupport.ExpectedWhiteComposite(200, 100, 50, 85);
        (byte R, byte G, byte B) mostly = ExtractionTestSupport.ExpectedWhiteComposite(200, 100, 50, 255);
        ExtractionTestSupport.AssertPixelNear(ExtractionTestSupport.ReadPixel(jpegPath, 4, 4), opaque.R, opaque.G, opaque.B, tolerance: 5);
        ExtractionTestSupport.AssertPixelNear(ExtractionTestSupport.ReadPixel(jpegPath, 12, 4), mixed.R, mixed.G, mixed.B, tolerance: 5);
        ExtractionTestSupport.AssertPixelNear(ExtractionTestSupport.ReadPixel(jpegPath, 12, 12), mostly.R, mostly.G, mostly.B, tolerance: 5);
    }

    [Fact]
    public async Task Unknown_image_bytes_fall_back_to_dat_in_raw_mode_and_fail_in_default_mode()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("input.pdf");
        byte[] garbage = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08];
        BuildUnknownDctImagePdf(pdf, garbage);

        ExtractResult rawResult = await RunAsync(pdf, temp.Combine("raw"), raw: true);
        Assert.Empty(rawResult.Failures);
        Assert.Equal(1, rawResult.ExtractedCount);
        Assert.Equal(["page_1_img_1.dat"], ExtractionTestSupport.FileNames(rawResult));
        Assert.Equal(garbage, await File.ReadAllBytesAsync(rawResult.Files[0].StagedPath));
        Assert.NotEmpty(rawResult.Warnings);

        ExtractResult defaultResult = await RunAsync(pdf, temp.Combine("default"), raw: false);
        Assert.Empty(defaultResult.Files);
        Assert.Equal(0, defaultResult.ExtractedCount);
        Assert.Single(defaultResult.Failures);
        Assert.Equal(1, defaultResult.Failures[0].PageNumber);
        Assert.Equal(1, defaultResult.Failures[0].ImageNumber);
    }

    private static void BuildUnknownDctImagePdf(string pdfPath, byte[] garbage)
    {
        using var document = new PdfDocument(new PdfWriter(pdfPath));
        PdfPage page = document.AddNewPage();
        var stream = new PdfStream();
        stream.Put(PdfName.Type, PdfName.XObject);
        stream.Put(PdfName.Subtype, PdfName.Image);
        stream.Put(PdfName.Width, new PdfNumber(2));
        stream.Put(PdfName.Height, new PdfNumber(2));
        stream.Put(PdfName.ColorSpace, PdfName.DeviceRGB);
        stream.Put(PdfName.BitsPerComponent, new PdfNumber(8));
        stream.SetData(garbage, false);
        stream.Put(PdfName.Filter, PdfName.DCTDecode);
        stream.MakeIndirect(document);
        ExtractionTestSupport.XObjects(page).Put(new PdfName("Im1"), stream.GetIndirectReference());
        ExtractionTestSupport.SetContent(page, "/Im1 Do\n");
    }

    [Fact]
    public async Task Encrypted_pdf_accepts_user_or_owner_password_and_rejects_missing_or_wrong_password()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("encrypted.pdf");
        const string userPassword = "user-secret";
        const string ownerPassword = "owner-secret";
        byte[] samples = RgbSamples((255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0));
        var writerProperties = new WriterProperties().SetStandardEncryption(
            Encoding.UTF8.GetBytes(userPassword),
            Encoding.UTF8.GetBytes(ownerPassword),
            EncryptionConstants.ALLOW_PRINTING | EncryptionConstants.ALLOW_COPY,
            EncryptionConstants.ENCRYPTION_AES_256);
        using (var document = new PdfDocument(new PdfWriter(pdf, writerProperties)))
        {
            PdfPage page = document.AddNewPage();
            ExtractionTestSupport.AddRawImage(document, page, "Im1", samples, PdfName.DeviceRGB, 2, 2);
            ExtractionTestSupport.SetContent(page, "/Im1 Do\n");
        }

        ExtractResult userResult = await RunAsync(pdf, temp.Combine("user"), raw: true, password: userPassword);
        Assert.Equal(1, userResult.ExtractedCount);
        Assert.Equal(["page_1_img_1.png"], ExtractionTestSupport.FileNames(userResult));

        ExtractResult ownerResult = await RunAsync(pdf, temp.Combine("owner"), raw: true, password: ownerPassword);
        Assert.Equal(1, ownerResult.ExtractedCount);

        PdfPasswordException missing = await Assert.ThrowsAsync<PdfPasswordException>(() => RunAsync(pdf, temp.Combine("missing"), raw: true));
        Assert.Contains("password", missing.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("iText", missing.Message, StringComparison.OrdinalIgnoreCase);

        PdfPasswordException wrong = await Assert.ThrowsAsync<PdfPasswordException>(() => RunAsync(pdf, temp.Combine("wrong"), raw: true, password: "not-the-password"));
        Assert.Contains("password", wrong.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(temp.Combine("missing")));
        Assert.False(Directory.Exists(temp.Combine("wrong")));
    }

    [Fact]
    public async Task Owner_only_password_pdf_opens_without_password_matching_iText_readability()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("owner-only.pdf");
        byte[] samples = RgbSamples((255, 0, 0), (0, 255, 0), (0, 255, 0), (255, 0, 0));
        var writerProperties = new WriterProperties().SetStandardEncryption(
            [],
            Encoding.UTF8.GetBytes("owner-secret"),
            EncryptionConstants.ALLOW_PRINTING,
            EncryptionConstants.ENCRYPTION_AES_256);
        using (var document = new PdfDocument(new PdfWriter(pdf, writerProperties)))
        {
            PdfPage page = document.AddNewPage();
            ExtractionTestSupport.AddRawImage(document, page, "Im1", samples, PdfName.DeviceRGB, 2, 2);
            ExtractionTestSupport.SetContent(page, "/Im1 Do\n");
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("no-password"), raw: true);
        Assert.Equal(1, result.ExtractedCount);
        ExtractResult withOwner = await RunAsync(pdf, temp.Combine("owner"), raw: true, password: "owner-secret");
        Assert.Equal(1, withOwner.ExtractedCount);
    }

    [Fact]
    public async Task Empty_results_produce_warnings_and_do_not_create_staging_output()
    {
        using var temp = new TemporaryDirectory();

        string textPdf = temp.Combine("text.pdf");
        using (var document = new PdfDocument(new PdfWriter(textPdf)))
        {
            PdfPage page = document.AddNewPage();
            ExtractionTestSupport.SetContent(page, "q 0 0 100 100 re f Q\n");
        }

        string textStaging = temp.Combine("text-staging");
        ExtractResult text = await RunAsync(textPdf, textStaging, raw: true);
        Assert.Equal(1, text.PageCount);
        Assert.Equal(0, text.ExtractedCount);
        Assert.Empty(text.Files);
        Assert.Empty(text.Failures);
        Assert.NotEmpty(text.Warnings);
        Assert.False(Directory.Exists(textStaging));

        string maskPdf = temp.Combine("mask-only.pdf");
        using (var document = new PdfDocument(new PdfWriter(maskPdf)))
        {
            PdfPage page = document.AddNewPage();
            PdfStream maskStream = ExtractionTestSupport.CreateStencilMask(document, [0xF0], 4, 2);
            ExtractionTestSupport.XObjects(page).Put(new PdfName("Mask1"), maskStream.GetIndirectReference());
            ExtractionTestSupport.SetContent(page, "/Mask1 Do\n");
        }

        string maskStaging = temp.Combine("mask-staging");
        ExtractResult mask = await RunAsync(maskPdf, maskStaging, raw: true);
        Assert.Equal(0, mask.ExtractedCount);
        Assert.Empty(mask.Files);
        Assert.NotEmpty(mask.Warnings);
        Assert.False(Directory.Exists(maskStaging));

        string zeroPagePdf = temp.Combine("zero.pdf");
        ExtractionTestSupport.WriteZeroPagePdf(zeroPagePdf);

        string zeroStaging = temp.Combine("zero-staging");
        ExtractResult zero = await RunAsync(zeroPagePdf, zeroStaging, raw: true);
        Assert.Equal(0, zero.PageCount);
        Assert.Equal(0, zero.ExtractedCount);
        Assert.Empty(zero.Files);
        Assert.NotEmpty(zero.Warnings);
        Assert.False(Directory.Exists(zeroStaging));
    }

    [Fact]
    public async Task Non_pdf_input_throws_operation_exception_and_cancelled_token_stops_before_writing()
    {
        using var temp = new TemporaryDirectory();
        string notPdf = temp.Combine("not.pdf");
        await File.WriteAllTextAsync(notPdf, "this is not a pdf document");
        await Assert.ThrowsAsync<OperationException>(() => RunAsync(notPdf, temp.Combine("staging"), raw: true));

        string validPdf = temp.Combine("valid.pdf");
        RawImagePdf(validPdf, RgbSamples((255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0)), 2, 2);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        string cancelledStaging = temp.Combine("cancelled");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(validPdf, cancelledStaging, raw: true, cancellationToken: cts.Token));
        Assert.False(Directory.Exists(cancelledStaging));
    }

    [Fact]
    public async Task Partial_failure_keeps_successful_files_and_failed_item_keeps_its_number()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("partial.pdf");
        using (var document = new PdfDocument(new PdfWriter(pdf)))
        {
            PdfPage page = document.AddNewPage();
            ExtractionTestSupport.AddRawImage(document, page, "Im1", RgbSamples((255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0)), PdfName.DeviceRGB, 2, 2);
            var bad = new PdfStream();
            bad.Put(PdfName.Type, PdfName.XObject);
            bad.Put(PdfName.Subtype, PdfName.Image);
            bad.Put(PdfName.Width, new PdfNumber(2));
            bad.Put(PdfName.Height, new PdfNumber(2));
            bad.Put(PdfName.ColorSpace, PdfName.DeviceRGB);
            bad.Put(PdfName.BitsPerComponent, new PdfNumber(8));
            bad.SetData(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04 }, false);
            bad.Put(PdfName.Filter, PdfName.DCTDecode);
            bad.MakeIndirect(document);
            ExtractionTestSupport.XObjects(page).Put(new PdfName("Bad"), bad.GetIndirectReference());
            ExtractionTestSupport.SetContent(page, "/Im1 Do\n/Bad Do\n");
        }

        ExtractResult result = await RunAsync(pdf, temp.Combine("staging"), raw: false);
        Assert.Equal(1, result.ExtractedCount);
        Assert.Equal(["page_1_img_1.jpg"], ExtractionTestSupport.FileNames(result));
        Assert.Single(result.Failures);
        Assert.Equal(1, result.Failures[0].PageNumber);
        Assert.Equal(2, result.Failures[0].ImageNumber);
        Assert.Equal(pdf, result.Failures[0].SourcePath);
        Assert.True(File.Exists(result.Files[0].StagedPath));
    }

    [Fact]
    public async Task All_failed_images_produce_no_files()
    {
        using var temp = new TemporaryDirectory();
        string pdf = temp.Combine("failed.pdf");
        BuildUnknownDctImagePdf(pdf, [0xDE, 0xAD, 0xBE, 0xEF, 1, 2, 3, 4]);
        string staging = temp.Combine("staging");
        ExtractResult result = await RunAsync(pdf, staging, raw: false);
        Assert.Equal(0, result.ExtractedCount);
        Assert.Empty(result.Files);
        Assert.Single(result.Failures);
        Assert.Equal(1, result.Failures[0].PageNumber);
        Assert.Equal(1, result.Failures[0].ImageNumber);
        Assert.False(Directory.Exists(staging));
    }
}
