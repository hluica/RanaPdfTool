using RanaPdfTool.Utils;

namespace RanaPdfTool.Output;

public sealed class PhysicalOutputFileSystem : IOutputFileSystem
{
    public bool EntryExists(string path) => PathHelper.EntryExists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool IsSymbolicLink(string path) => PathHelper.IsSymbolicLink(path);

    public void CreateDirectory(string path) => _ = Directory.CreateDirectory(path);

    public void MoveEntry(string sourcePath, string destinationPath)
    {
        if (Directory.Exists(sourcePath) && PathHelper.IsSymbolicLink(sourcePath))
            Directory.Move(sourcePath, destinationPath);
        else
            File.Move(sourcePath, destinationPath, overwrite: false);
    }

    public void DeleteEntry(string path)
    {
        if (Directory.Exists(path) && !PathHelper.IsSymbolicLink(path))
            Directory.Delete(path, recursive: true);
        else
            File.Delete(path);
    }

    public void DeleteDirectory(string path, bool recursive) => Directory.Delete(path, recursive);
}
