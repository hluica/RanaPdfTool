using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Tests;

public sealed class PerformanceTests
{
    [Fact]
    [Trait("Category", "Performance")]
    public async Task Merge_EightyLargePngs_PeakRssStaysUnderOneGiB()
    {
        Assert.True(OperatingSystem.IsLinux(), "Performance tests must run on Linux CI.");
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("src");
        _ = Directory.CreateDirectory(source);
        var random = new Random(20261231);
        for (int i = 0; i < 80; i++)
        {
            using var image = new Image<Rgba32>(1400, 1400);
            var rowBytes = new byte[1400 * 4];
            image.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < accessor.Height; y++)
                {
                    random.NextBytes(rowBytes);
                    for (int alpha = 3; alpha < rowBytes.Length; alpha += 4)
                        rowBytes[alpha] = 255;
                    MemoryMarshal.Cast<byte, Rgba32>(rowBytes).CopyTo(accessor.GetRowSpan(y));
                }
            });
            image.Save(System.IO.Path.Combine(source, $"image-{i:D2}.png"), new PngEncoder());
        }

        string assembly = System.IO.Path.Combine(AppContext.BaseDirectory, "RanaPdfTool.dll");
        string outputPdf = temp.Combine("book.pdf");
        var start = new ProcessStartInfo("/usr/bin/time")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in new[]
        {
            "-v", "dotnet", assembly, "merge", "-s", source, "-d", outputPdf, "--memory-budget", "1024"
        })
            start.ArgumentList.Add(arg);
        start.Environment["NO_COLOR"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start /usr/bin/time.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        await process.WaitForExitAsync(timeout.Token);
        string err = await stderr;
        string outText = await stdout;

        Assert.True(process.ExitCode == 0, $"Merge failed ({process.ExitCode}). stdout={outText} stderr={err}");
        Assert.True(File.Exists(outputPdf), "The merge did not create its output PDF.");
        Match match = Regex.Match(err, @"Maximum resident set size \(kbytes\):\s*(\d+)");
        Assert.True(match.Success, $"Could not read peak RSS from /usr/bin/time -v output: {err}");
        long peakKib = long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.InRange(peakKib, 1, 1_048_576);
    }
}
