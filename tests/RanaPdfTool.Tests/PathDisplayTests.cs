using System.Text.RegularExpressions;

using RanaPdfTool.Utils;

namespace RanaPdfTool.Tests;

public sealed class PathDisplayTests
{
    [Fact]
    public void Sanitize_ReplacesEveryControlCharacter()
    {
        string value = "a\nb\tc\r\u001bd";
        string sanitized = PathHelper.SanitizeForDisplay(value);
        Assert.Equal("a\\u000Ab\\u0009c\\u000D\\u001Bd", sanitized);
        Assert.DoesNotContain('\n', sanitized);
        Assert.DoesNotContain('\u001b', sanitized);
    }

    [Fact]
    public void FileLink_UsesWellFormedUriAndEscapedDisplayText()
    {
        using var temp = new TemporaryDirectory();
        string path = temp.Combine("a b#?%[x]\u001b.pdf");
        File.WriteAllText(path, "x");

        string markup = MarkupHelper.FileLinkMarkup(path);
        Match match = Regex.Match(markup, @"^\[link=([^\]]+)\](.*)\[/\]$");
        Assert.True(match.Success);
        var uri = new Uri(match.Groups[1].Value);
        Assert.Equal(path, uri.LocalPath);
        Assert.False(match.Groups[2].Value.Contains('\u001b'));
        Assert.True(match.Groups[2].Value.Contains("\\u001B", StringComparison.Ordinal));
    }
}
