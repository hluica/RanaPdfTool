using RanaPdfTool.Errors;
using RanaPdfTool.Models;

namespace RanaPdfTool.Utils;

public static class NodeHelper
{
    private static readonly HashSet<string> ValidExtensions
        = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png" };

    /// <summary>Scans a source tree while skipping symlinks and directory reparse points below the root.</summary>
    public static DirectoryScanResult BuildDirectoryTree(
        DirectoryInfo rootInfo,
        IComparer<string> comparer,
        CancellationToken cancellationToken = default)
    {
        var failures = new List<ProcessingFailure>();
        var warnings = new List<string>();

        DirectoryNode root = Scan(rootInfo, isRoot: true);
        return new DirectoryScanResult(root, failures, warnings);

        DirectoryNode Scan(DirectoryInfo directory, bool isRoot)
        {
            cancellationToken.ThrowIfCancellationRequested();

            FileInfo[] fileInfos;
            DirectoryInfo[] directoryInfos;
            try
            {
                fileInfos = directory.GetFiles();
                directoryInfos = directory.GetDirectories();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                if (isRoot)
                    throw new OperationException($"Unable to enumerate source directory: {directory.FullName} ({ex.Message})", ex);

                failures.Add(new ProcessingFailure(
                    Path.GetFullPath(directory.FullName),
                    $"Unable to read directory: {ex.Message}"));
                return new DirectoryNode { Name = directory.Name };
            }

            var node = new DirectoryNode { Name = directory.Name };

            foreach (FileInfo file in fileInfos.OrderBy(f => f.FullName, comparer))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!ValidExtensions.Contains(file.Extension))
                    continue;

                if (IsSkippedLink(file))
                {
                    warnings.Add($"Skipped symbolic link: {Path.GetFullPath(file.FullName)}");
                    continue;
                }

                node.Files.Add(file.FullName);
            }

            foreach (DirectoryInfo subdirectory in directoryInfos.OrderBy(d => d.Name, comparer))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsSkippedLink(subdirectory) || (subdirectory.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    warnings.Add($"Skipped symbolic link or directory junction: {Path.GetFullPath(subdirectory.FullName)}");
                    continue;
                }

                DirectoryNode child = Scan(subdirectory, isRoot: false);
                if (child.TotalFileCount() > 0)
                    node.Children.Add(child);
            }

            return node;
        }
    }

    private static bool IsSkippedLink(FileSystemInfo info)
    {
        try
        {
            return info.LinkTarget != null;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Flattens every directory node's file list in deterministic tree order.</summary>
    public static IEnumerable<List<string>> GetAllFileLists(DirectoryNode node)
    {
        yield return node.Files;
        foreach (DirectoryNode child in node.Children)
        {
            foreach (List<string> list in GetAllFileLists(child))
                yield return list;
        }
    }
}
