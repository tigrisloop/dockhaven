using System.IO;
using Dockhaven.Files;

namespace Dockhaven.Services;

/// <summary>Why a quick action on a picture or video did not happen. <see cref="Key"/> is the text to show.</summary>
internal sealed class MediaActionException(string key, Exception? inner = null) : Exception(key, inner)
{
    internal string Key => Message;
}

/// <summary>
/// Where the result of a quick action goes. It is written completely next to the original under a temporary name, then moved.
/// An original is replaced only when asked, and then goes to the Recycle Bin after the new file stands. A failure or a cancel
/// leaves the original and no half file.
/// </summary>
internal static class MediaOutput
{
    /// <summary>A picture or video on a drive of this PC: what the quick actions are offered for. Reads nothing.</summary>
    internal static bool Offers(string? path) => ShortcutPolicy.IsLocalFullPath(path) && FileKinds.Of(path!) is FileKind.Image or FileKind.Video;

    /// <summary>"stem.ext", or "stem (2).ext" and so on: a name nothing has.</summary>
    internal static string FreeName(string folder, string stem, string extension)
    {
        var path = Path.Combine(folder, stem + extension);
        for (var i = 2; File.Exists(path) || Directory.Exists(path); i++) path = Path.Combine(folder, $"{stem} ({i}){extension}");
        return path;
    }

    /// <summary><paramref name="write"/> makes the whole new file at the path it gets. Gives the path the result ended up at.</summary>
    private static readonly Dictionary<CancellationTokenSource, Task> Running = [];

    /// <summary>Cancels every running job and waits for it to clear its unfinished file: for when Dockhaven ends.</summary>
    internal static void CancelAll(TimeSpan wait)
    {
        Task ended;
        lock (Running)
        {
            foreach (var job in Running.Keys) _ = job.CancelAsync();
            ended = Task.WhenAll(Running.Values);
        }
        // WhenAny: the cancelled jobs must not make this wait throw.
        if (!Task.WhenAny(ended).Wait(wait)) AppLog.Write("Quick actions: a job did not stop in time.");
    }

    internal static async Task<string> WriteAsync(string source, string extension, bool replace, Func<string, CancellationToken, Task> write,
        Func<string, Task<bool>> recycle, CancellationToken token)
    {
        using var job = CancellationTokenSource.CreateLinkedTokenSource(token);
        // Off the caller's thread: quitting waits on that thread, so the cleanup must not need it.
        var running = Task.Run(() => FileOperations.Tracked(() => // an update of the dock waits
            Write(source, extension, replace, write, recycle, job.Token)));
        lock (Running) Running.Add(job, running);
        try { return await running; }
        finally { lock (Running) Running.Remove(job); }
    }

    private static async Task<string> Write(string source, string extension, bool replace, Func<string, CancellationToken, Task> write,
        Func<string, Task<bool>> recycle, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var folder = Path.GetDirectoryName(source)!;
        var stem = Path.GetFileNameWithoutExtension(source);
        var partial = Path.Combine(folder, $"{stem}.{Guid.NewGuid().ToString("N")[..8]}.partial{extension}");
        try
        {
            await write(partial, token);
            token.ThrowIfCancellationRequested();
            if (new FileInfo(partial) is not { Exists: true, Length: > 0 }) throw new MediaActionException("MediaFailed");
            var made = FreeName(folder, stem, extension);
            File.Move(partial, made);
            if (!replace) return made;

            try { await recycle(source); }
            catch when (File.Exists(source)) { File.Delete(made); throw; }
            // What the disk says decides, not the answer: the new file is only removed while the original is still there.
            if (File.Exists(source))
            {
                File.Delete(made);
                throw new MediaActionException("MediaKeptOriginal");
            }
            if (!extension.Equals(Path.GetExtension(source), StringComparison.OrdinalIgnoreCase)) return made;
            try { File.Move(made, source); return source; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return made; }
        }
        finally { await Remove(partial); }
    }

    private static async Task Remove(string partial)
    {
        // A cancelled encoder can hold its file a moment longer.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try { File.Delete(partial); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(100); }
        }
        AppLog.Write("Quick actions: an unfinished file could not be removed.");
    }
}
