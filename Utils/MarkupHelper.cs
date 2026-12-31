using Spectre.Console;

namespace RanaPdfTool.Utils;

public static class MarkupHelper
{
    public static string FileLinkMarkup(string target)
        => FileLinkMarkup(target, target);

    public static string FileLinkMarkup(string path, string displayText)
    {
        string fullPath = PathHelper.ResolveAbsolutePath(path);
        // AbsoluteUri leaves square brackets unescaped, which would terminate Spectre's [link=...] markup.
        string uri = new Uri(fullPath).AbsoluteUri.Replace("[", "%5B").Replace("]", "%5D");
        string safeDisplay = Markup.Escape(PathHelper.SanitizeForDisplay(displayText));
        return $"[link={uri}]{safeDisplay}[/]";
    }
}
