using System.IO;
using System.Security.Cryptography;

namespace Dockhaven.Services;

/// <summary>
/// A settings file that cannot be read is never saved over without a copy of it. Every loader of such a file calls
/// <see cref="Keep"/> before it uses its defaults, and every saver asks <see cref="Holds"/> first.
/// </summary>
internal static class UnreadableFile
{
    private static readonly HashSet<string> Held = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Told = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Damaged content is copied to <c>name.bad</c> (a later, different damage to <c>name.hash.bad</c>, so the first copy stays).
    /// A file that could not be read at all (locked, access denied), or not copied, is not saved over until Dockhaven starts again.
    /// </summary>
    internal static void Keep(string path, Exception? error = null)
    {
        var name = Path.GetFileName(path);
        // Defaults take the place of this file now: a settings sync must ask about them, not send them over the folder.
        SettingsSync.Forget(Path.GetDirectoryName(path)!);
        if (error is not (IOException or UnauthorizedAccessException))
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                var copy = path + ".bad";
                if (File.Exists(copy) && !File.ReadAllBytes(copy).AsSpan().SequenceEqual(bytes))
                    copy = $"{path}.{Convert.ToHexString(SHA256.HashData(bytes))[..8]}.bad";
                if (!File.Exists(copy)) File.WriteAllBytes(copy, bytes);
                AppLog.Write($"{name} is damaged; a copy is kept as {Path.GetFileName(copy)}.");
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex; }
        }
        lock (Held) Held.Add(Path.GetFullPath(path));
        AppLog.Write($"{name} could not be read and will not be saved over until Dockhaven starts again: {error.GetType().Name}");
    }

    /// <summary>Whether a failed save of this file is to be said: every time, but only once while it is held.</summary>
    internal static bool Tell(string path)
    {
        var full = Path.GetFullPath(path);
        lock (Held) return !Held.Contains(full) || Told.Add(full);
    }

    internal static bool Holds(string path)
    {
        lock (Held) return Held.Contains(Path.GetFullPath(path));
    }
}
