using System.IO;

namespace Dockhaven.Services;

/// <summary>
/// The files a restore has just written. The running dock still holds the old settings and saves them while it closes (and
/// when a delayed save comes due), so from here on nothing in this process writes those files: the next start reads them.
/// Every save of a file that a backup holds asks here first.
/// </summary>
internal static class RestoredFiles
{
    private static readonly HashSet<string> Kept = new(StringComparer.OrdinalIgnoreCase);

    internal static void Keep(string path)
    {
        lock (Kept) Kept.Add(Path.GetFullPath(path));
    }

    /// <summary>A restore was undone: the file is saved as before.</summary>
    internal static void Release(string path)
    {
        lock (Kept) Kept.Remove(Path.GetFullPath(path));
    }

    internal static bool Keeps(string path)
    {
        lock (Kept) return Kept.Contains(Path.GetFullPath(path));
    }

    /// <summary>For tests: a real restore keeps its files until the process ends.</summary>
    internal static void Clear()
    {
        lock (Kept) Kept.Clear();
    }
}
