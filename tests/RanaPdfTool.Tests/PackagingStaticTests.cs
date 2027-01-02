using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RanaPdfTool.Tests;

/// <summary>
/// Static checks for packaging, release workflows, documentation and the license-expiry check.
/// These tests only read version-controlled files plus the current Six Labors license key.
/// </summary>
[Trait("Category", "Packaging")]
public sealed class PackagingStaticTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string CiYaml = ReadRepoFile(".github/workflows/ci.yml");
    private static readonly string ReleaseYaml = ReadRepoFile(".github/workflows/release.yml");
    private static readonly string DependabotYaml = ReadRepoFile(".github/dependabot.yml");
    private static readonly string Readme = ReadRepoFile("Readme.md");
    private static readonly string Notices = ReadRepoFile("THIRD-PARTY-NOTICES.md");

    private static readonly (string Name, string Version, string License)[] RuntimePackages =
    [
        ("itext", "9.8.2", "AGPL-3.0"),
        ("itext.bouncy-castle-adapter", "9.8.2", "AGPL-3.0"),
        ("Microsoft.Extensions.DependencyInjection", "11.0.1", "MIT"),
        ("Microsoft.IO.RecyclableMemoryStream", "4.0.1", "MIT"),
        ("NaturalSort.Extension", "4.4.1", "MIT"),
        ("SixLabors.ImageSharp", "4.1.4", "Six Labors Split License"),
        ("Spectre.Console", "0.58.0", "MIT"),
        ("Spectre.Console.Cli", "0.58.0", "MIT"),
        ("BouncyCastle.Cryptography", "2.7.0", "MIT"),
        ("itext.commons", "9.8.2", "AGPL-3.0"),
        ("Microsoft.DotNet.PlatformAbstractions", "1.1.0", "MIT"),
        ("Microsoft.Extensions.DependencyInjection.Abstractions", "11.0.1", "MIT"),
        ("Microsoft.Extensions.DependencyModel", "10.0.2", "MIT"),
        ("Microsoft.Extensions.Logging", "5.0.0", "MIT"),
        ("Microsoft.Extensions.Logging.Abstractions", "5.0.0", "MIT"),
        ("Microsoft.Extensions.Options", "5.0.0", "MIT"),
        ("Microsoft.Extensions.Primitives", "5.0.0", "MIT"),
        ("Spectre.Console.Ansi", "0.58.0", "MIT"),
        ("System.IO.Hashing", "8.0.0", "MIT"),
        ("System.Security.Cryptography.Pkcs", "6.0.5", "MIT"),
        ("System.Security.Cryptography.Xml", "6.0.2", "MIT"),
    ];

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "RanaPdfTool.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root from the test output directory.");
    }

    private static string ReadRepoFile(string relativePath)
    {
        string path = Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(path), "Expected repository file to exist: " + relativePath);
        // git may check YAML out with CRLF on Windows; parse a normalized LF view.
        return File.ReadAllText(path).Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static string HeaderOf(string workflowYaml)
    {
        int jobsIndex = workflowYaml.IndexOf("\njobs:", StringComparison.Ordinal);
        Assert.True(jobsIndex > 0, "Workflow must contain a top-level jobs section.");
        return workflowYaml[..jobsIndex];
    }

    private static string JobSection(string workflowYaml, string jobName)
    {
        string anchor = "\n  " + jobName + ":\n";
        int start = workflowYaml.IndexOf(anchor, StringComparison.Ordinal);
        Assert.True(start >= 0, "Workflow must contain the job '" + jobName + "'.");
        start += anchor.Length;
        var next = Regex.Match(workflowYaml[start..], @"\n  [A-Za-z0-9_-]+:\n");
        return next.Success ? workflowYaml[start..(start + next.Index)] : workflowYaml[start..];
    }

    [Fact]
    public void GlobalJsonPinsSdk404WithRollForwardDisabled()
    {
        using var document = JsonDocument.Parse(ReadRepoFile("global.json"));
        var sdk = document.RootElement.GetProperty("sdk");
        Assert.Equal("10.0.404", sdk.GetProperty("version").GetString());
        Assert.Equal("disable", sdk.GetProperty("rollForward").GetString());
    }

    [Fact]
    public void CiWorkflowRunsPushAndPullRequestOnWindowsAndLinux()
    {
        string header = HeaderOf(CiYaml);
        Assert.Contains("push:", header, StringComparison.Ordinal);
        Assert.Contains("pull_request:", header, StringComparison.Ordinal);
        Assert.DoesNotContain("workflow_dispatch", CiYaml, StringComparison.Ordinal);

        string testJob = JobSection(CiYaml, "test");
        Assert.Contains("windows-latest", testJob, StringComparison.Ordinal);
        Assert.Contains("ubuntu-latest", testJob, StringComparison.Ordinal);
        Assert.DoesNotContain("macos-latest", testJob, StringComparison.Ordinal);
        Assert.Contains("dotnet restore --locked-mode", testJob, StringComparison.Ordinal);
        Assert.Contains("dotnet format RanaPdfTool.slnx --no-restore --verify-no-changes", testJob, StringComparison.Ordinal);
        Assert.Contains("dotnet build -c Release --no-restore", testJob, StringComparison.Ordinal);
        Assert.Contains("-p:ContinuousIntegrationBuild=true", testJob, StringComparison.Ordinal);
        Assert.Contains("dotnet test tests/RanaPdfTool.Tests/RanaPdfTool.Tests.csproj -c Release --no-build", testJob, StringComparison.Ordinal);
        Assert.Contains("--filter \"Category!=Rendering&Category!=Performance\"", testJob, StringComparison.Ordinal);

        string rendering = JobSection(CiYaml, "linux-rendering");
        Assert.Contains("ubuntu-latest", rendering, StringComparison.Ordinal);
        Assert.Contains("ghostscript", rendering, StringComparison.Ordinal);
        Assert.Contains("--filter \"Category=Rendering\"", rendering, StringComparison.Ordinal);

        string performance = JobSection(CiYaml, "linux-performance");
        Assert.Contains("ubuntu-latest", performance, StringComparison.Ordinal);
        Assert.Contains("/usr/bin/time", performance, StringComparison.Ordinal);
        Assert.Contains("--filter \"Category=Performance\"", performance, StringComparison.Ordinal);
    }

    [Fact]
    public void AllWorkflowActionsArePinnedToFullCommitShas()
    {
        string[] workflows = [.. Directory.GetFiles(Path.Combine(RepoRoot, ".github", "workflows")).Where(path => path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase))];
        Assert.NotEmpty(workflows);

        int usesCount = 0;
        foreach (string workflow in workflows)
        {
            foreach (string line in File.ReadAllLines(workflow))
            {
                var match = Regex.Match(line, @"^\s*(?:-\s*)?uses:\s*(\S+)");
                if (!match.Success)
                    continue;

                string reference = match.Groups[1].Value;
                if (reference.StartsWith("./", StringComparison.Ordinal))
                    continue;

                usesCount++;
                Assert.True(
                    Regex.IsMatch(reference, "@[0-9a-f]{40}$"),
                    "Action reference in " + Path.GetFileName(workflow) + " must be pinned to a 40-character commit SHA: " + reference);
                Assert.DoesNotContain("@v", reference, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.True(usesCount >= 5, "Expected the workflows to use pinned third-party actions.");
    }

    [Fact]
    public void ReleaseWorkflowIsTagOnlyAndUsesLeastPrivilege()
    {
        string header = HeaderOf(ReleaseYaml);
        Assert.Contains("push:", header, StringComparison.Ordinal);
        Assert.Contains("tags:", header, StringComparison.Ordinal);
        Assert.Contains("'v*'", header, StringComparison.Ordinal);
        Assert.DoesNotContain("workflow_dispatch", ReleaseYaml, StringComparison.Ordinal);
        Assert.DoesNotContain("pull_request", header, StringComparison.Ordinal);
        Assert.DoesNotContain("branches", header, StringComparison.Ordinal);
        Assert.DoesNotContain("dotnet nuget push", ReleaseYaml, StringComparison.Ordinal);
        Assert.DoesNotContain("nuget.org", ReleaseYaml, StringComparison.OrdinalIgnoreCase);

        Assert.Matches(new Regex(@"(?m)^permissions:\s*\n\s+contents:\s*read\s*$"), header);
        Assert.DoesNotContain("contents: write", header, StringComparison.Ordinal);

        string release = JobSection(ReleaseYaml, "release");
        Assert.Matches(new Regex(@"(?m)^    permissions:\s*\n\s+contents:\s*write\s*$"), release);
        Assert.Contains("needs: package", release, StringComparison.Ordinal);

        string package = JobSection(ReleaseYaml, "package");
        Assert.Contains("needs: [test, linux-rendering, linux-performance]", package, StringComparison.Ordinal);
        Assert.Matches(new Regex(@"(?m)^    permissions:\s*\n\s+contents:\s*read\s*$"), package);
        Assert.Contains("verify-release-tag.sh", package, StringComparison.Ordinal);
        Assert.Contains("check-sixlabors-license.sh", package, StringComparison.Ordinal);
        Assert.Contains("dotnet pack RanaPdfTool.csproj -c Release", package, StringComparison.Ordinal);
        Assert.Contains("-p:ContinuousIntegrationBuild=true", package, StringComparison.Ordinal);
        Assert.Contains("verify-nupkg.sh", package, StringComparison.Ordinal);
        Assert.Contains("sha256sum", package, StringComparison.Ordinal);
        Assert.Contains("RanaPdfTool.${{ steps.tag.outputs.version }}.nupkg", package, StringComparison.Ordinal);
        Assert.Contains("RanaPdfTool.${{ steps.tag.outputs.version }}.nupkg.sha256", package, StringComparison.Ordinal);

        Assert.Contains("tag_name: ${{ github.ref_name }}", release, StringComparison.Ordinal);
        Assert.Contains("fail_on_unmatched_files: true", release, StringComparison.Ordinal);
        Assert.Contains("softprops/action-gh-release@", release, StringComparison.Ordinal);
        Assert.Contains("RanaPdfTool.${{ needs.package.outputs.version }}.nupkg", release, StringComparison.Ordinal);
        Assert.Contains("RanaPdfTool.${{ needs.package.outputs.version }}.nupkg.sha256", release, StringComparison.Ordinal);
        Assert.Contains("sha256sum -c", release, StringComparison.Ordinal);

        string test = JobSection(ReleaseYaml, "test");
        Assert.Contains("windows-latest", test, StringComparison.Ordinal);
        Assert.Contains("ubuntu-latest", test, StringComparison.Ordinal);
        Assert.DoesNotContain("macos-latest", test, StringComparison.Ordinal);
        Assert.Contains("dotnet format RanaPdfTool.slnx --no-restore --verify-no-changes", test, StringComparison.Ordinal);
        Assert.Contains("dotnet test tests/RanaPdfTool.Tests/RanaPdfTool.Tests.csproj -c Release --no-build", test, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryCheckoutStepDisablesCredentialPersistence()
    {
        foreach (string workflow in new[] { CiYaml, ReleaseYaml })
        {
            int checkoutCount = Regex.Matches(workflow, "actions/checkout@[0-9a-f]{40}").Count;
            int disabledCount = Regex.Matches(workflow, "persist-credentials: false").Count;
            Assert.True(checkoutCount > 0, "Expected at least one checkout step.");
            Assert.Equal(checkoutCount, disabledCount);
        }
    }

    [Fact]
    public void DependabotTracksActionsAndNuGetWeekly()
    {
        Assert.Contains("version: 2", DependabotYaml, StringComparison.Ordinal);
        Assert.Contains("package-ecosystem: \"github-actions\"", DependabotYaml, StringComparison.Ordinal);
        Assert.Contains("package-ecosystem: \"nuget\"", DependabotYaml, StringComparison.Ordinal);
        Assert.Equal(3, Regex.Matches(DependabotYaml, "interval: \"weekly\"").Count);
    }

    [Fact]
    public void ReadmeDocumentsTheCompleteFivePointZeroContract()
    {
        string[] required =
        [
            ".NET 10 运行时",
            "10.0.404",
            "rollForward",
            "PowerShell 7",
            "Windows、macOS、Linux",
            "退出码",
            "130",
            "--on-conflict",
            "--memory-budget",
            "--dpi <INT>",
            "--password",
            "--suffix",
            "--overwrite",
            "--subfolder",
            "--verbose",
            "--quiet",
            "--raw",
            "--resize",
            "page_<页号>_img_<序号>",
            ".dat",
            "EXIF",
            "DPI",
            "72",
            "1024",
            "64–16384",
            "自然排序",
            "文件先于子目录",
            "符号链接",
            "目录联接",
            "权限位",
            "AGPL-3.0",
            "THIRD-PARTY-NOTICES.md",
            "v5.0.0",
            "v5.0.1",
            "v5.1.0",
            "v5.1.1",
            "v5.1.2",
            "v4.0.1",
            "v3.2.2",
            "v3.0.3",
            "2026-03-05",
            "未发布",
            "Six Labors Split License",
            "sixlabors.lic",
            "2028-01-27",
            "5.0.0 迁移与破坏性变更",
            "fail",
            "rename",
            "overwrite",
            "ImageMask",
            "Form XObject",
            "内联图片",
            "Decode",
            "内存预算",
            "书签",
            "统一提交事务",
            "进度显示",
            "Scanning",
            "Preparing images",
            "Composing PDF",
            "Extracting images",
            "Validating images",
            "Committing",
            "Inspecting pages",
            "Resizing pages",
            "NO_COLOR",
            "TERM=dumb",
            "AutoClear(true)",
        ];

        foreach (string token in required)
            Assert.Contains(token, Readme, StringComparison.Ordinal);

        Assert.DoesNotContain("按完整路径", Readme, StringComparison.Ordinal);
        Assert.DoesNotContain("全局自然排序", Readme, StringComparison.Ordinal);
        Assert.DoesNotContain("--follow-symlinks", Readme, StringComparison.Ordinal);
        Assert.DoesNotContain("--background", Readme, StringComparison.Ordinal);
        Assert.DoesNotContain("--allow-empty", Readme, StringComparison.Ordinal);
        Assert.DoesNotContain("Newtonsoft.Json", Readme, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadmeAndNoticesListEveryRuntimeDependency()
    {
        foreach ((string name, string version, string license) in RuntimePackages)
        {
            Assert.Contains(name, Readme, StringComparison.Ordinal);
            Assert.Contains(version, Readme, StringComparison.Ordinal);

            string? row = Notices
                .Split('\n')
                .FirstOrDefault(line => line.Contains(name, StringComparison.Ordinal) && line.Contains(version, StringComparison.Ordinal));
            Assert.True(row is not null, "THIRD-PARTY-NOTICES.md has no row for " + name + " " + version + ".");
            Assert.Contains(license, row!, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("Six Labors Split License", Notices, StringComparison.Ordinal);
        Assert.Contains("BouncyCastle.Cryptography", Notices, StringComparison.Ordinal);
        Assert.Contains("Microsoft.Extensions.DependencyInjection.Abstractions", Notices, StringComparison.Ordinal);
        Assert.Contains("sixlabors.lic", Notices, StringComparison.Ordinal);

        int runtimeRows = Notices
            .Split('\n')
            .Count(line => line.StartsWith("| ", StringComparison.Ordinal)
                && !line.StartsWith("| 包", StringComparison.Ordinal)
                && !line.StartsWith("| ---", StringComparison.Ordinal)
                && !line.Contains("（测试）", StringComparison.Ordinal));
        Assert.True(runtimeRows >= RuntimePackages.Length, "Expected at least " + RuntimePackages.Length + " runtime dependency rows, found " + runtimeRows + ".");
    }

    [Fact]
    public void CurrentSixLaborsLicenseIsValidAndExpiresOn20280127()
    {
        string content = ReadRepoFile("sixlabors.lic");
        var match = Regex.Match(content, "ExpiryDateUtc=([^;]+)");
        Assert.True(match.Success, "sixlabors.lic must contain ExpiryDateUtc=.");

        Assert.True(
            DateTimeOffset.TryParse(
                match.Groups[1].Value,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var expiry),
            "ExpiryDateUtc must be a parseable UTC timestamp.");
        Assert.Equal(new DateTime(2028, 1, 27), expiry.UtcDateTime.Date);
        Assert.True(expiry > DateTimeOffset.UtcNow, "The Six Labors license key must not be expired.");
    }

    [Fact]
    public void LicenseCheckScriptHandlesExpiredInvalidNearAndFarDates()
    {
        string bash = FindBash();
        string script = Path.Combine(RepoRoot, "scripts", "check-sixlabors-license.sh");
        Assert.True(File.Exists(script), "scripts/check-sixlabors-license.sh must exist.");

        string temp = Path.Combine(Path.GetTempPath(), "rana-license-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(temp);
        try
        {
            string expired = WriteLicense(temp, "expired.lic", DateTime.UtcNow.AddDays(-1));
            var expiredResult = RunBash(bash, script, expired);
            Assert.NotEqual(0, expiredResult.ExitCode);
            Assert.Contains("expired", expiredResult.StdErr, StringComparison.OrdinalIgnoreCase);

            string invalid = WriteLicense(temp, "invalid.lic", null, "Id=x;ExpiryDateUtc=not-a-date;Key=y");
            var invalidResult = RunBash(bash, script, invalid);
            Assert.NotEqual(0, invalidResult.ExitCode);
            Assert.Contains("not a valid UTC timestamp", invalidResult.StdErr, StringComparison.OrdinalIgnoreCase);

            string missing = Path.Combine(temp, "missing.lic");
            File.WriteAllText(missing, "Id=x;Key=y");
            var missingResult = RunBash(bash, script, missing);
            Assert.NotEqual(0, missingResult.ExitCode);

            string near = WriteLicense(temp, "near.lic", DateTime.UtcNow.AddDays(30));
            var nearResult = RunBash(bash, script, near);
            Assert.Equal(0, nearResult.ExitCode);
            Assert.Contains("warning", nearResult.StdOut, StringComparison.OrdinalIgnoreCase);

            string far = WriteLicense(temp, "far.lic", DateTime.UtcNow.AddDays(400));
            var farResult = RunBash(bash, script, far);
            Assert.Equal(0, farResult.ExitCode);
            Assert.Contains("valid until", farResult.StdOut, StringComparison.OrdinalIgnoreCase);

            var current = RunBash(bash, script, Path.Combine(RepoRoot, "sixlabors.lic"));
            Assert.Equal(0, current.ExitCode);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void ReleaseTagScriptAcceptsMatchingTagAndRejectsMismatch()
    {
        string bash = FindBash();
        string script = Path.Combine(RepoRoot, "scripts", "verify-release-tag.sh");
        Assert.True(File.Exists(script), "scripts/verify-release-tag.sh must exist.");

        var ok = RunBash(bash, script, "v5.1.2");
        Assert.Equal(0, ok.ExitCode);

        var mismatch = RunBash(bash, script, "v5.1.3");
        Assert.NotEqual(0, mismatch.ExitCode);
        Assert.Contains("does not match", mismatch.StdErr, StringComparison.OrdinalIgnoreCase);

        var badPrefix = RunBash(bash, script, "5.1.2");
        Assert.NotEqual(0, badPrefix.ExitCode);
    }

    private static string WriteLicense(string directory, string fileName, DateTime? expiryUtc, string? rawContent = null)
    {
        string path = Path.Combine(directory, fileName);
        string content = rawContent ?? ("Id=test;Kind=Community;ExpiryDateUtc=" + expiryUtc!.Value.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ") + ";Key=test");
        File.WriteAllText(path, content);
        return path;
    }

    private static string FindBash()
    {
        if (!OperatingSystem.IsWindows())
            return "bash";

        string[] candidates =
        [
            @"C:\Program Files\Git\bin\bash.exe",
            @"C:\Program Files\Git\usr\bin\bash.exe",
            @"C:\Program Files (x86)\Git\bin\bash.exe",
        ];
        return candidates.FirstOrDefault(File.Exists) ?? "bash";
    }

    private static ProcessResult RunBash(string bash, string script, params string[] arguments)
    {
        // Git Bash on Windows accepts forward-slash drive paths in arguments; normalise them explicitly.
        static string Normalize(string value)
            => OperatingSystem.IsWindows() ? value.Replace('\\', '/') : value;

        ProcessStartInfo startInfo = new()
        {
            FileName = bash,
            WorkingDirectory = RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(Normalize(script));
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(Normalize(argument));

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start bash.");
        string standardOutput = process.StandardOutput.ReadToEnd();
        string standardError = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(60_000), "The shell script did not finish within 60 seconds.");
        return new ProcessResult(process.ExitCode, standardOutput, standardError);
    }

    private sealed record ProcessResult(int ExitCode, string StdOut, string StdErr);
}
