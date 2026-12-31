using System.Globalization;
using System.Text;

namespace RanaPdfTool.Utils;

public static class PathHelper
{
    public static string ResolveAbsolutePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Path cannot be empty.");

        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            throw new ArgumentException("Path contains invalid characters.");

        return Path.GetFullPath(path, Directory.GetCurrentDirectory());
    }

    /// <summary>Replaces every Unicode control character with the literal \uXXXX form.</summary>
    public static string SanitizeForDisplay(string value)
    {
        if (string.IsNullOrEmpty(value))
            return value ?? string.Empty;

        StringBuilder? builder = null;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsControl(c))
            {
                builder ??= new StringBuilder(value.Length + 16).Append(value, 0, i);
                _ = builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                _ = builder?.Append(c);
            }
        }

        return builder?.ToString() ?? value;
    }

    /// <summary>True for a regular file, directory, valid symlink, or dangling symlink entry.</summary>
    public static bool EntryExists(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
            return true;

        try
        {
            if (new FileInfo(path).LinkTarget != null)
                return true;
            if (new DirectoryInfo(path).LinkTarget != null)
                return true;
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return false;
    }

    public static bool IsSymbolicLink(string path)
    {
        try
        {
            if (new FileInfo(path).LinkTarget != null)
                return true;
            if (new DirectoryInfo(path).LinkTarget != null)
                return true;
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return false;
    }

    /// <summary>Resolves a chain of file symlinks to its final target. Returns the input path if it is not a link.</summary>
    public static string ResolveFinalTarget(string path)
    {
        try
        {
            FileSystemInfo? resolved = new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true);
            if (resolved != null)
                return Path.GetFullPath(resolved.FullName);
        }
        catch (IOException ex)
        {
            throw new ArgumentException("The symbolic link target cannot be resolved.", ex);
        }

        return path;
    }

    /// <summary>Finds the first <c>name (n).ext</c> path that is absent, treating dangling links as existing.</summary>
    public static string GetUniqueFilePath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return fullPath;

        string directory = Path.GetDirectoryName(fullPath)!;
        string filename = Path.GetFileNameWithoutExtension(fullPath);
        string extension = Path.GetExtension(fullPath);

        string newPath = fullPath;
        int counter = 1;
        while (EntryExists(newPath))
        {
            newPath = Path.Combine(directory, $"{filename} ({counter}){extension}");
            counter++;
            if (counter > 100_000)
                throw new InvalidOperationException("Unable to find an unused output path.");
        }

        return newPath;
    }

    /// <summary>Returns the nearest existing directory at or above <see cref="directory"/>.</summary>
    public static string GetNearestExistingDirectory(string directory)
    {
        string current = Path.GetFullPath(directory);
        while (!Directory.Exists(current))
        {
            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
                throw new DirectoryNotFoundException($"No existing parent directory for '{directory}'.");
            current = parent;
        }

        return current;
    }
}
