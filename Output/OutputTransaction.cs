using RanaPdfTool.Errors;
using RanaPdfTool.Utils;

namespace RanaPdfTool.Output;

public enum ConflictMode
{
    Fail,
    Rename,
    Overwrite
}

public sealed record PendingOutput(string StagedPath, string FinalPath);

/// <summary>Shared transactional output writer used by all three commands.</summary>
public sealed class OutputTransaction : IDisposable
{
    private readonly IOutputFileSystem _fs;
    private bool _disposed;

    private OutputTransaction(string targetDirectory, IOutputFileSystem fileSystem)
    {
        _fs = fileSystem;
        string existingDirectory = PathHelper.GetNearestExistingDirectory(targetDirectory);
        StagingRoot = Path.Combine(existingDirectory, $".ranapdftool-{Guid.NewGuid():N}.tmp");
        _fs.CreateDirectory(StagingRoot);
        MakePrivateDirectory(StagingRoot);
    }

    public string StagingRoot { get; }
    public string? CleanupWarning { get; private set; }

    public static OutputTransaction ForFileTarget(string finalFilePath, IOutputFileSystem? fileSystem = null)
    {
        string parent = Path.GetDirectoryName(Path.GetFullPath(finalFilePath))!;
        return new OutputTransaction(parent, fileSystem ?? new PhysicalOutputFileSystem());
    }

    public static OutputTransaction ForDirectoryTarget(string outputDirectory, IOutputFileSystem? fileSystem = null)
        => new(Path.GetFullPath(outputDirectory), fileSystem ?? new PhysicalOutputFileSystem());

    public string GetStagedPath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Invalid staged file name.", nameof(fileName));
        return Path.Combine(StagingRoot, fileName);
    }

    /// <summary>
    /// Resolves conflicts for all outputs, then moves them into place. Cancellation is observed only
    /// before the first mutation; after that the transaction runs to completion or rolls back.
    /// </summary>
    public IReadOnlyList<string> Commit(
        IReadOnlyList<PendingOutput> outputs,
        ConflictMode mode,
        CancellationToken cancellationToken,
        Action<int>? onItemPlaced = null)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(OutputTransaction));
        if (outputs.Count == 0)
            return [];

        cancellationToken.ThrowIfCancellationRequested();

        foreach (PendingOutput output in outputs)
        {
            if (!_fs.EntryExists(output.StagedPath))
                throw new OperationException($"Staged output is missing: {output.StagedPath}");
        }

        var planned = new List<PlannedPlacement>(outputs.Count);
        var plannedPaths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        bool backupsRequired = false;

        // Phase 1: validate conflicts and compute final paths without modifying anything.
        foreach (PendingOutput output in outputs)
        {
            string original = Path.GetFullPath(output.FinalPath);
            string finalPath;
            bool exists = _fs.EntryExists(original);

            switch (mode)
            {
                case ConflictMode.Fail:
                    if (exists || plannedPaths.Contains(original))
                        throw new OutputConflictException($"Output already exists: {original}");
                    finalPath = original;
                    break;
                case ConflictMode.Rename:
                    finalPath = ResolveRenamedPath(original, exists, plannedPaths);
                    break;
                case ConflictMode.Overwrite:
                    if (_fs.DirectoryExists(original) && !_fs.IsSymbolicLink(original))
                        throw new OutputConflictException($"Output path is a directory: {original}");
                    if (plannedPaths.Contains(original))
                        throw new OutputConflictException($"Duplicate output target: {original}");
                    finalPath = original;
                    backupsRequired |= exists;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }

            if (!plannedPaths.Add(finalPath))
                throw new OutputConflictException($"Duplicate output target: {finalPath}");
            planned.Add(new PlannedPlacement(output.StagedPath, finalPath, exists && mode == ConflictMode.Overwrite));
        }

        var createdDirectories = new List<string>();
        var backups = new List<PlannedPlacement>();
        var placed = new List<PlannedPlacement>();
        string backupRoot = Path.Combine(StagingRoot, $"backup-{Guid.NewGuid():N}");

        try
        {
            // Phase 2: create missing parent directories (tracking them for rollback).
            foreach (PlannedPlacement placement in planned)
                EnsureDirectory(Path.GetDirectoryName(placement.FinalPath)!, createdDirectories);

            // Phase 3: move every existing target to a same-volume backup.
            foreach (PlannedPlacement placement in planned)
            {
                if (!placement.HasBackup)
                    continue;
                _fs.CreateDirectory(backupRoot);
                string backupPath = Path.Combine(backupRoot, $"b{backups.Count:D6}-{Path.GetFileName(placement.FinalPath)}");
                _fs.MoveEntry(placement.FinalPath, backupPath);
                placement.BackupPath = backupPath;
                backups.Add(placement);
            }

            // Phase 4: place complete new files. No overwrite=true is ever used.
            foreach (PlannedPlacement placement in planned)
            {
                _fs.MoveEntry(placement.StagedPath, placement.FinalPath);
                placed.Add(placement);
                if (onItemPlaced != null)
                    TryRun(() => onItemPlaced(placed.Count));
            }

            // Success: discard backups and staging only after every file is in place.
            if (backupsRequired && _fs.EntryExists(backupRoot))
                _fs.DeleteDirectory(backupRoot, recursive: true);
            TryDeleteStaging();

            return planned.Select(p => p.FinalPath).ToArray();
        }
        catch
        {
            // Roll back in reverse order. Rollback failures must not hide the original error.
            for (int i = placed.Count - 1; i >= 0; i--)
            {
                TryRun(() => _fs.DeleteEntry(placed[i].FinalPath));
            }

            for (int i = backups.Count - 1; i >= 0; i--)
            {
                PlannedPlacement placement = backups[i];
                TryRun(() =>
                {
                    if (placement.BackupPath != null && _fs.EntryExists(placement.BackupPath))
                        _fs.MoveEntry(placement.BackupPath, placement.FinalPath);
                });
            }

            for (int i = createdDirectories.Count - 1; i >= 0; i--)
            {
                string directory = createdDirectories[i];
                TryRun(() =>
                {
                    if (_fs.DirectoryExists(directory))
                        _fs.DeleteDirectory(directory, recursive: false);
                });
            }

            throw;
        }
    }

    private string ResolveRenamedPath(string original, bool exists, HashSet<string> planned)
    {
        if (!exists && !planned.Contains(original))
            return original;

        string directory = Path.GetDirectoryName(original)!;
        string stem = Path.GetFileNameWithoutExtension(original);
        string extension = Path.GetExtension(original);
        for (int counter = 1; counter <= 100_000; counter++)
        {
            string candidate = Path.Combine(directory, $"{stem} ({counter}){extension}");
            if (!_fs.EntryExists(candidate) && !planned.Contains(candidate))
                return candidate;
        }

        throw new OperationException($"Unable to find an unused name for '{original}'.");
    }

    private void EnsureDirectory(string directory, List<string> created)
    {
        if (_fs.DirectoryExists(directory))
            return;

        var missing = new Stack<string>();
        string current = directory;
        while (!_fs.DirectoryExists(current))
        {
            missing.Push(current);
            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
                break;
            current = parent;
        }

        while (missing.Count > 0)
        {
            string next = missing.Pop();
            _fs.CreateDirectory(next);
            created.Add(next);
        }
    }

    private void TryDeleteStaging()
    {
        try
        {
            if (_fs.DirectoryExists(StagingRoot))
                _fs.DeleteDirectory(StagingRoot, recursive: true);
        }
        catch (Exception ex)
        {
            CleanupWarning = $"Failed to remove staging directory: {StagingRoot} ({ex.Message})";
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        TryDeleteStaging();
    }

    private static void TryRun(Action action)
    {
        try
        {
            action();
        }
        catch
        {
            // Preserve the original exception and continue best-effort rollback.
        }
    }

    private static void MakePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
            return;
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private sealed class PlannedPlacement(string stagedPath, string finalPath, bool hasBackup)
    {
        public string StagedPath { get; } = stagedPath;
        public string FinalPath { get; } = finalPath;
        public bool HasBackup { get; } = hasBackup;
        public string? BackupPath { get; set; }
    }
}
