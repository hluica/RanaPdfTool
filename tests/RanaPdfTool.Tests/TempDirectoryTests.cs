using RanaPdfTool.Output;

namespace RanaPdfTool.Tests;

public sealed class TempDirectoryTests
{
    [Fact]
    public void PrivateTempDirectory_IsUserOnly_AndCleansUp()
    {
        PrivateTempDirectory directory = PrivateTempDirectory.Create();
        string filePath = directory.GetFilePath("probe.bin");
        using (FileStream stream = PrivateFiles.CreateNew(filePath))
            stream.WriteByte(1);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(directory.Path));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(filePath));
        }

        string root = directory.Path;
        directory.Dispose();
        Assert.False(Directory.Exists(root));
        Assert.Null(directory.CleanupWarning);
    }
}
