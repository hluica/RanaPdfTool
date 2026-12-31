namespace RanaPdfTool.Output;

public interface IOutputFileSystem
{
    bool EntryExists(string path);
    bool DirectoryExists(string path);
    bool IsSymbolicLink(string path);
    void CreateDirectory(string path);
    void MoveEntry(string sourcePath, string destinationPath);
    void DeleteEntry(string path);
    void DeleteDirectory(string path, bool recursive);
}
