using System.IO;

namespace Dockhaven.Services;

/// <summary>A restore was undone only in part: some files may hold the backup's content. The previous ones are all in <see cref="Folder"/>.</summary>
internal sealed class RestoreUndoException(string folder, Exception inner) : IOException("A restore could not be undone. The previous files are in " + folder, inner)
{
    internal string Folder => folder;
}

/// <summary>
/// One restore of a set of settings files: all of them are replaced or none, and <see cref="Undo"/> puts the old ones back.
/// The old files are copied to a folder of this attempt below "backup-before-restore", so a later restore keeps them.
/// </summary>
internal sealed class RestoreAttempt
{
    private const string Staged = ".restore.tmp";
    private readonly string _copies;
    private readonly List<(string Path, string? Copy)> _replaced = [];

    private RestoreAttempt(string copies) => _copies = copies;

    internal int Count => _replaced.Count;

    internal static RestoreAttempt Replace(string directory, IReadOnlyList<(string Name, byte[] Bytes)> files)
    {
        var attempt = new RestoreAttempt(Path.Combine(directory, "backup-before-restore", $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}"));
        Directory.CreateDirectory(attempt._copies);
        try
        {
            // Every new file is written beside its target and every old one copied before the first one is replaced.
            foreach (var (name, bytes) in files)
            {
                var path = Path.Combine(directory, name);
                File.WriteAllBytes(path + Staged, bytes);
                if (File.Exists(path)) File.Copy(path, Path.Combine(attempt._copies, name));
            }
            foreach (var (name, _) in files)
            {
                var path = Path.Combine(directory, name);
                var copy = Path.Combine(attempt._copies, name);
                // Moved over the target, so a crash or full disk never leaves a half-written settings file.
                File.Move(path + Staged, path, overwrite: true);
                attempt._replaced.Add((path, File.Exists(copy) ? copy : null));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var (name, _) in files)
            {
                try { File.Delete(Path.Combine(directory, name) + Staged); }
                catch (Exception left) when (left is IOException or UnauthorizedAccessException) { AppLog.Write($"A restore left {name}{Staged} behind: {left.Message}"); }
            }
            attempt.Undo();
            throw;
        }
        // Only once every file is in place: after a failed restore the dock goes on saving as before.
        foreach (var (path, _) in attempt._replaced) RestoredFiles.Keep(path);
        return attempt;
    }

    /// <summary>
    /// Puts every replaced file back (one the restore created is removed) and lets the dock save again, also when a file could not be
    /// put back: the dock stays open, and what is changed from then on must not be lost.
    /// </summary>
    internal void Undo()
    {
        Exception? failure = null;
        foreach (var (path, copy) in _replaced)
        {
            try
            {
                if (copy is null) File.Delete(path);
                else
                {
                    File.Copy(copy, path + Staged, overwrite: true);
                    File.Move(path + Staged, path, overwrite: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Write($"A restore could not put {path} back: {ex.Message}");
                failure = ex;
            }
            RestoredFiles.Release(path);
        }
        if (failure is not null) throw new RestoreUndoException(_copies, failure);
    }
}
