using RanaPdfTool.Errors;
using RanaPdfTool.Output;

namespace RanaPdfTool.Tests;

public sealed class OutputTransactionTests
{
    [Fact]
    public void FailMode_DoesNotModifyExistingTarget()
    {
        using var temp = new TemporaryDirectory();
        string target = temp.Combine("book.pdf");
        File.WriteAllText(target, "old");
        using OutputTransaction transaction = OutputTransaction.ForFileTarget(target);
        string staged = transaction.GetStagedPath("new.pdf");
        File.WriteAllText(staged, "new");

        Assert.Throws<OutputConflictException>(() => transaction.Commit([new PendingOutput(staged, target)], ConflictMode.Fail, CancellationToken.None));
        Assert.Equal("old", File.ReadAllText(target));
    }

    [Fact]
    public void RenameMode_ChoosesNextFreeNameAndPreservesExisting()
    {
        using var temp = new TemporaryDirectory();
        string target = temp.Combine("book.pdf");
        string second = temp.Combine("book (1).pdf");
        File.WriteAllText(target, "old");
        File.WriteAllText(second, "older");
        using OutputTransaction transaction = OutputTransaction.ForFileTarget(target);
        string staged = transaction.GetStagedPath("new.pdf");
        File.WriteAllText(staged, "new");

        IReadOnlyList<string> committed = transaction.Commit([new PendingOutput(staged, target)], ConflictMode.Rename, CancellationToken.None);

        Assert.Equal(temp.Combine("book (2).pdf"), committed[0]);
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Equal("older", File.ReadAllText(second));
        Assert.Equal("new", File.ReadAllText(committed[0]));
    }

    [Fact]
    public void OverwriteMode_ReplacesRegularTarget()
    {
        using var temp = new TemporaryDirectory();
        string target = temp.Combine("book.pdf");
        File.WriteAllText(target, "old");
        using OutputTransaction transaction = OutputTransaction.ForFileTarget(target);
        string staged = transaction.GetStagedPath("new.pdf");
        File.WriteAllText(staged, "new");

        IReadOnlyList<string> committed = transaction.Commit([new PendingOutput(staged, target)], ConflictMode.Overwrite, CancellationToken.None);

        Assert.Equal(target, committed[0]);
        Assert.Equal("new", File.ReadAllText(target));
    }

    [Fact]
    public void OverwriteMode_ReplacesSymlinkEntryButNotItsTarget()
    {
        using var temp = new TemporaryDirectory();
        string real = temp.Combine("real.pdf");
        string link = temp.Combine("link.pdf");
        File.WriteAllText(real, "real-old");
        File.CreateSymbolicLink(link, real);
        using OutputTransaction transaction = OutputTransaction.ForFileTarget(link);
        string staged = transaction.GetStagedPath("new.pdf");
        File.WriteAllText(staged, "new");

        IReadOnlyList<string> committed = transaction.Commit([new PendingOutput(staged, link)], ConflictMode.Overwrite, CancellationToken.None);

        Assert.Equal(link, committed[0]);
        Assert.Equal("new", File.ReadAllText(link));
        Assert.Equal("real-old", File.ReadAllText(real));
        Assert.Null(new FileInfo(link).LinkTarget);
    }

    [Fact]
    public void OverwriteMode_RejectsDirectoryTarget()
    {
        using var temp = new TemporaryDirectory();
        string target = temp.Combine("folder");
        _ = Directory.CreateDirectory(target);
        using OutputTransaction transaction = OutputTransaction.ForDirectoryTarget(temp.Path);
        string staged = transaction.GetStagedPath("new.pdf");
        File.WriteAllText(staged, "new");

        Assert.Throws<OutputConflictException>(() => transaction.Commit([new PendingOutput(staged, target)], ConflictMode.Overwrite, CancellationToken.None));
        Assert.True(Directory.Exists(target));
    }

    [Fact]
    public void CommitFailure_RollsBackPlacedFilesAndBackups()
    {
        using var temp = new TemporaryDirectory();
        string targetA = temp.Combine("a.pdf");
        string targetB = temp.Combine("b.pdf");
        File.WriteAllText(targetA, "old-a");
        File.WriteAllText(targetB, "old-b");
        var fs = new FaultingFileSystem { FailPlacementNumber = 2 };
        using OutputTransaction transaction = OutputTransaction.ForFileTarget(targetA, fs);
        string stagedA = transaction.GetStagedPath("a-new.pdf");
        string stagedB = transaction.GetStagedPath("b-new.pdf");
        File.WriteAllText(stagedA, "new-a");
        File.WriteAllText(stagedB, "new-b");

        _ = Assert.Throws<IOException>(() => transaction.Commit(
            [new PendingOutput(stagedA, targetA), new PendingOutput(stagedB, targetB)],
            ConflictMode.Overwrite,
            CancellationToken.None));

        Assert.Equal("old-a", File.ReadAllText(targetA));
        Assert.Equal("old-b", File.ReadAllText(targetB));
        transaction.Dispose();
        Assert.False(Directory.Exists(transaction.StagingRoot));
    }

    [Fact]
    public void PreCancelledToken_DoesNotMutateAnything()
    {
        using var temp = new TemporaryDirectory();
        string target = temp.Combine("book.pdf");
        using OutputTransaction transaction = OutputTransaction.ForFileTarget(target);
        string staged = transaction.GetStagedPath("new.pdf");
        File.WriteAllText(staged, "new");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        _ = Assert.ThrowsAny<OperationCanceledException>(() => transaction.Commit([new PendingOutput(staged, target)], ConflictMode.Fail, cts.Token));
        Assert.False(File.Exists(target));
        Assert.True(File.Exists(staged));
    }

    [Fact]
    public void CommitCallback_ReportsEachPlacementAndIsolatesCallbackFailure()
    {
        using var temp = new TemporaryDirectory();
        string targetA = temp.Combine("a.pdf");
        string targetB = temp.Combine("b.pdf");
        using OutputTransaction transaction = OutputTransaction.ForFileTarget(targetA);
        string stagedA = transaction.GetStagedPath("a-new.pdf");
        string stagedB = transaction.GetStagedPath("b-new.pdf");
        File.WriteAllText(stagedA, "new-a");
        File.WriteAllText(stagedB, "new-b");
        var callbacks = new List<int>();

        IReadOnlyList<string> committed = transaction.Commit(
            [new PendingOutput(stagedA, targetA), new PendingOutput(stagedB, targetB)],
            ConflictMode.Fail,
            CancellationToken.None,
            count =>
            {
                callbacks.Add(count);
                throw new InvalidOperationException("Progress callbacks must not affect the transaction.");
            });

        Assert.Equal([1, 2], callbacks);
        Assert.Equal(2, committed.Count);
        Assert.Equal("new-a", File.ReadAllText(targetA));
        Assert.Equal("new-b", File.ReadAllText(targetB));
    }

    private sealed class FaultingFileSystem : IOutputFileSystem
    {
        private readonly PhysicalOutputFileSystem _inner = new();
        private int _placementMoves;
        public int FailPlacementNumber { get; set; }

        public bool EntryExists(string path) => _inner.EntryExists(path);
        public bool DirectoryExists(string path) => _inner.DirectoryExists(path);
        public bool IsSymbolicLink(string path) => _inner.IsSymbolicLink(path);
        public void CreateDirectory(string path) => _inner.CreateDirectory(path);
        public void DeleteEntry(string path) => _inner.DeleteEntry(path);
        public void DeleteDirectory(string path, bool recursive) => _inner.DeleteDirectory(path, recursive);

        public void MoveEntry(string sourcePath, string destinationPath)
        {
            bool isStagedPlacement = sourcePath.Contains(".ranapdftool-", StringComparison.Ordinal)
                && !sourcePath.Contains("backup-", StringComparison.Ordinal)
                && (destinationPath.EndsWith("a.pdf", StringComparison.Ordinal) || destinationPath.EndsWith("b.pdf", StringComparison.Ordinal));
            if (isStagedPlacement)
            {
                _placementMoves++;
                if (_placementMoves == FailPlacementNumber)
                    throw new IOException("Injected placement failure.");
            }
            _inner.MoveEntry(sourcePath, destinationPath);
        }
    }
}
