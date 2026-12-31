using RanaPdfTool.Utils;

namespace RanaPdfTool.Output;

/// <summary>A per-run private directory under the system temp directory.</summary>
public sealed class PrivateTempDirectory : IDisposable
{
    private PrivateTempDirectory(string path)
    {
        Path = path;
    }

    public string Path { get; }
    public string? CleanupWarning { get; private set; }

    public static PrivateTempDirectory Create()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RanaPdfTool");
        if (!Directory.Exists(root))
            _ = Directory.CreateDirectory(root);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string path = System.IO.Path.Combine(root, Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(path);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return new PrivateTempDirectory(path);
    }

    public string GetFilePath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Invalid temporary file name.", nameof(fileName));
        return System.IO.Path.Combine(Path, fileName);
    }

    public FileStream CreatePrivateFile(string path)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                foreach (string file in Directory.EnumerateFileSystemEntries(Path, "*", SearchOption.AllDirectories))
                {
                    if (!OperatingSystem.IsWindows() && File.Exists(file) && !PathHelper.IsSymbolicLink(file))
                        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (Exception ex)
        {
            CleanupWarning = $"Failed to remove temporary directory: {Path} ({ex.Message})";
        }
    }
}
