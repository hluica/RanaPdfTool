using System.Text.RegularExpressions;

namespace RanaPdfTool.Tests;

public sealed class CliContractTests
{
    [Fact]
    public async Task Version_Is510WithOptionalCommit()
    {
        using var temp = new TemporaryDirectory();
        CliResult result = await CliRunner.RunAsync(temp.Path, "--version");
        Assert.Equal(0, result.ExitCode);
        Assert.Matches(new Regex(@"^5\.1\.0(\+[0-9a-f]{40})?\r?\n?$"), result.Stdout);
        Assert.Equal(string.Empty, result.Stderr);
    }

    [Theory]
    [InlineData("MERGE")]
    [InlineData("unknown")]
    public async Task UnknownOrWrongCaseCommand_Exits2WithoutStack(string command)
    {
        using var temp = new TemporaryDirectory();
        CliResult result = await CliRunner.RunAsync(temp.Path, command);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("[ERROR]", result.Stderr);
        Assert.DoesNotContain("   at ", result.Stderr);
        Assert.DoesNotContain("Unexpected Error Happened", result.Stderr);
    }

    [Theory]
    [InlineData("merge", "--bogus")]
    [InlineData("merge", "--Raw")]
    [InlineData("merge", "--rawr")]
    [InlineData("extract", "--background", "white")]
    [InlineData("merge", "--follow-symlinks")]
    [InlineData("merge", "--overwrite")]
    [InlineData("extract", "--overwrite")]
    [InlineData("resize", "-d", "out")]
    public async Task UnknownOption_Exits2(params string[] args)
    {
        using var temp = new TemporaryDirectory();
        CliResult result = await CliRunner.RunAsync(temp.Path, args);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("[ERROR]", result.Stderr);
        Assert.DoesNotContain("   at ", result.Stderr);
    }

    [Theory]
    [InlineData("merge")]
    [InlineData("merge", "-s", ".")]
    [InlineData("extract")]
    [InlineData("resize")]
    public async Task MissingRequiredOption_Exits2(params string[] args)
    {
        using var temp = new TemporaryDirectory();
        CliResult result = await CliRunner.RunAsync(temp.Path, args);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("[ERROR]", result.Stderr);
    }

    [Theory]
    [InlineData("merge", "-s", "x", "-d", "y.pdf", "-q", "0")]
    [InlineData("merge", "-s", "x", "-d", "y.pdf", "-q", "101")]
    [InlineData("extract", "-f", "x.pdf", "-q", "0")]
    [InlineData("merge", "-s", "x", "-d", "y.pdf", "--raw", "-q", "90")]
    [InlineData("extract", "-f", "x.pdf", "--raw", "-q", "90")]
    [InlineData("merge", "-s", "x", "-d", "y.pdf", "--dpi", "0")]
    [InlineData("merge", "-s", "x", "-d", "y.pdf", "--dpi", "2401")]
    [InlineData("merge", "-s", "x", "-d", "y.pdf", "--memory-budget", "63")]
    [InlineData("merge", "-s", "x", "-d", "y.pdf", "--memory-budget", "16385")]
    [InlineData("merge", "-s", "x", "-d", "y.pdf", "--on-conflict", "Rename")]
    [InlineData("merge", "-s", "x", "-d", "y.pdf", "--verbose", "--quiet")]
    [InlineData("resize", "-f", "x.pdf", "--overwrite", "--on-conflict", "fail")]
    [InlineData("resize", "-f", "x.pdf", "-s", "")]
    [InlineData("resize", "-f", "x.pdf", "-s", " ")]
    [InlineData("resize", "-f", "x.pdf", "-s", ".")]
    [InlineData("resize", "-f", "x.pdf", "-s", "..")]
    [InlineData("resize", "-f", "x.pdf", "-s", "a/b")]
    [InlineData("resize", "-f", "x.pdf", "-s", "a\\b")]
    [InlineData("resize", "-f", "x.pdf", "-s", "resized.")]
    [InlineData("resize", "-f", "x.pdf", "-s", "resized ")]
    public async Task InvalidValues_Exit2(params string[] args)
    {
        using var temp = new TemporaryDirectory();
        CliResult result = await CliRunner.RunAsync(temp.Path, args);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("[ERROR]", result.Stderr);
        Assert.DoesNotContain("   at ", result.Stderr);
    }

    [Fact]
    public async Task Help_ListsOptionsAndExcludesForbiddenOptions()
    {
        using var temp = new TemporaryDirectory();
        foreach (string command in new[] { "merge", "extract", "resize" })
        {
            CliResult result = await CliRunner.RunAsync(temp.Path, command, "--help");
            Assert.Equal(0, result.ExitCode);
            Assert.DoesNotContain("--bogus", result.Stdout);
            Assert.DoesNotContain("--follow-symlinks", result.Stdout);
            Assert.DoesNotContain("--background", result.Stdout);
            Assert.DoesNotContain("--allow-empty", result.Stdout);
        }

        CliResult mergeHelp = await CliRunner.RunAsync(temp.Path, "merge", "--help");
        Assert.Contains("--on-conflict", mergeHelp.Stdout);
        Assert.Contains("--memory-budget", mergeHelp.Stdout);
        Assert.Contains("--dpi", mergeHelp.Stdout);
        CliResult extractHelp = await CliRunner.RunAsync(temp.Path, "extract", "--help");
        Assert.Contains("--password", extractHelp.Stdout);
        Assert.Contains("progress", mergeHelp.Stdout, StringComparison.OrdinalIgnoreCase);
        CliResult resizeHelp = await CliRunner.RunAsync(temp.Path, "resize", "--help");
        Assert.Contains("--suffix", resizeHelp.Stdout);
        Assert.Contains("--on-conflict", resizeHelp.Stdout);
    }
}
