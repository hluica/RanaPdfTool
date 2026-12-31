using System.Diagnostics;
using System.Text;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace RanaPdfTool.Tests;

public sealed class ScriptTests
{
    [Fact]
    public async Task DirectInvocation_ZeroAndNonZeroChild_ExitAsDocumented_AndPassThroughOutput()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("books (1) #%");
        string good = System.IO.Path.Combine(source, "title (A)");
        _ = Directory.CreateDirectory(good);
        WriteJpeg(System.IO.Path.Combine(good, "image.jpg"));

        string target = temp.Combine("out with spaces") + System.IO.Path.DirectorySeparatorChar;
        string? fakeLog = CreateFakeToolIfNeeded(temp);
        Dictionary<string, string?> env = ToolEnvironment(temp, fakeLog);

        CliResult success = await RunPowerShellAsync(temp.Path, env,
            "-NoProfile", "-File", ScriptPath(), "-Source", source, "-Target", target);
        Assert.Equal(0, success.ExitCode);
        Assert.True(Directory.Exists(target));
        if (fakeLog != null)
        {
            string log = await File.ReadAllTextAsync(fakeLog);
            Assert.Contains("--source", log);
            Assert.Contains(good, log);
            Assert.Contains("--destination", log);
            Assert.Contains(System.IO.Path.GetFullPath(target).TrimEnd(System.IO.Path.DirectorySeparatorChar), log);
            Assert.Contains("--resize", log);
            Assert.Contains("fake stdout ok", success.Stdout);
        }

        string bad = System.IO.Path.Combine(source, "bad folder");
        _ = Directory.CreateDirectory(bad);
        WriteJpeg(System.IO.Path.Combine(bad, "image.jpg"));
        if (fakeLog != null)
        {
            env["RANAPDF_FAKE_FAIL_PATH"] = bad;
        }
        else
        {
            // The real tool exits 1 for a partial success, so make bad folder partly invalid.
            await File.WriteAllTextAsync(System.IO.Path.Combine(bad, "bad.jpg"), "not an image");
        }

        CliResult partial = await RunPowerShellAsync(temp.Path, env,
            "-NoProfile", "-File", ScriptPath(), "-Source", source, "-Target", target);
        Assert.Equal(1, partial.ExitCode);
        Assert.Contains("failed to process", partial.Stdout + partial.Stderr);
        Assert.Contains("bad folder", partial.Stdout);
        if (fakeLog != null)
            Assert.Contains("fake stderr failing", partial.Stderr);
    }

    [Fact]
    public async Task DirectInvocation_InvalidSourceTargetOrMissingTool_Returns2Or1()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("source");
        _ = Directory.CreateDirectory(source);
        string sourceFile = temp.Combine("source-file.txt");
        await File.WriteAllTextAsync(sourceFile, "x");
        string targetFile = temp.Combine("target-file.txt");
        await File.WriteAllTextAsync(targetFile, "x");
        string emptyPath = temp.Combine("empty-bin");
        _ = Directory.CreateDirectory(emptyPath);
        Dictionary<string, string?> env = new() { ["PATH"] = emptyPath };

        CliResult sourceIsFile = await RunPowerShellAsync(temp.Path, env,
            "-NoProfile", "-File", ScriptPath(), "-Source", sourceFile, "-Target", temp.Combine("out1"));
        Assert.Equal(2, sourceIsFile.ExitCode);

        CliResult targetIsFile = await RunPowerShellAsync(temp.Path, env,
            "-NoProfile", "-File", ScriptPath(), "-Source", source, "-Target", targetFile);
        Assert.Equal(2, targetIsFile.ExitCode);

        CliResult missingTargetValue = await RunPowerShellAsync(temp.Path, env,
            "-NoProfile", "-File", ScriptPath(), "-Source", source);
        Assert.Equal(2, missingTargetValue.ExitCode);

        CliResult missingTool = await RunPowerShellAsync(temp.Path, env,
            "-NoProfile", "-File", ScriptPath(), "-Source", source, "-Target", temp.Combine("out2"));
        Assert.Equal(1, missingTool.ExitCode);
    }

    [Fact]
    public async Task PointSourcedInvocation_DoesNotExitHost_AndReturnsFailureSet()
    {
        using var temp = new TemporaryDirectory();
        string source = temp.Combine("source");
        string good = System.IO.Path.Combine(source, "good");
        string bad = System.IO.Path.Combine(source, "bad");
        _ = Directory.CreateDirectory(good);
        _ = Directory.CreateDirectory(bad);
        WriteJpeg(System.IO.Path.Combine(good, "image.jpg"));
        WriteJpeg(System.IO.Path.Combine(bad, "image.jpg"));
        string? fakeLog = CreateFakeToolIfNeeded(temp);
        Dictionary<string, string?> env = ToolEnvironment(temp, fakeLog);
        if (fakeLog != null)
        {
            env["RANAPDF_FAKE_FAIL_PATH"] = bad;
        }
        else
        {
            await File.WriteAllTextAsync(System.IO.Path.Combine(bad, "bad.jpg"), "not an image");
        }

        string target = temp.Combine("out");
        string command = $"$ErrorActionPreference = 'Stop'; . '{Escape(ScriptPath())}'; "
            + $"$r = Merge-Pdf -Source '{Escape(source)}' -Target '{Escape(target)}'; "
            + "Write-Output ('RESULT:' + $r.Status + ':' + $r.FailedCount + ':' + $r.Total); Write-Output 'HOST_OK'";
        CliResult result = await RunPowerShellAsync(temp.Path, env, "-NoProfile", "-Command", command);

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("RESULT:Failed:1:2", result.Stdout);
        Assert.Contains("HOST_OK", result.Stdout);
    }

    private static string ScriptPath()
        => System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Merge-Pdf.ps1"));

    private static string? CreateFakeToolIfNeeded(TemporaryDirectory temp)
    {
        if (OperatingSystem.IsWindows())
            return null;
        string bin = temp.Combine("fake-bin");
        _ = Directory.CreateDirectory(bin);
        string log = temp.Combine("fake-args.log");
        string tool = System.IO.Path.Combine(bin, "RanaPdfTool");
        string script = "#!/bin/sh\n"
            + "{ echo BEGIN; for a in \"$@\"; do echo \"$a\"; done; echo END; } >> \"$RANAPDF_FAKE_LOG\"\n"
            + "for a in \"$@\"; do if [ \"$a\" = \"$RANAPDF_FAKE_FAIL_PATH\" ]; then echo \"fake stdout failing\"; echo \"fake stderr failing\" >&2; exit 1; fi; done\n"
            + "echo 'fake stdout ok'\n";
        File.WriteAllText(tool, script);
        File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return log;
    }

    private static Dictionary<string, string?> ToolEnvironment(TemporaryDirectory temp, string? fakeLog)
    {
        string bin = fakeLog != null ? temp.Combine("fake-bin") : AppContext.BaseDirectory;
        string path = bin + System.IO.Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? string.Empty);
        var env = new Dictionary<string, string?> { ["PATH"] = path };
        if (fakeLog != null)
            env["RANAPDF_FAKE_LOG"] = fakeLog;
        return env;
    }

    private static async Task<CliResult> RunPowerShellAsync(string workingDirectory, IReadOnlyDictionary<string, string?> environment, params string[] args)
    {
        string pwsh = FindPowerShell();
        var start = new ProcessStartInfo(pwsh)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        foreach ((string key, string? value) in environment)
        {
            if (value is null)
                start.Environment.Remove(key);
            else
                start.Environment[key] = value;
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start pwsh.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("PowerShell script timed out.");
        }
        return new CliResult(process.ExitCode, await stdout, await stderr);
    }

    private static string FindPowerShell()
    {
        string exe = OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh";
        string? path = Environment.GetEnvironmentVariable("PATH");
        foreach (string directory in (path ?? string.Empty).Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = System.IO.Path.Combine(directory, exe);
            if (File.Exists(candidate))
                return candidate;
        }
        throw new InvalidOperationException("PowerShell 7 (pwsh) was not found on PATH.");
    }

    private static string Escape(string value) => value.Replace("'", "''");

    private static void WriteJpeg(string path)
    {
        using var image = new Image<Rgba32>(24, 24, new Rgba32(100, 120, 140));
        image.Save(path, new JpegEncoder { Quality = 90 });
    }
}
