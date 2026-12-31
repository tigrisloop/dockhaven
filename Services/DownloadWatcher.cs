using System.IO;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>An unfinished file that is growing: what it will be called and its size so far (the full size is not known).</summary>
internal readonly record struct Download(int Id, string Name, long Size);

/// <summary>
/// Watches a folder for browsers' unfinished files. Only one that grows counts: old ones left behind are never shown. Windows
/// reports a growing size late or not at all, so the few files that may be growing are also looked at every two seconds; with
/// none, there is only the folder watcher. Only names and sizes are read, a file is never opened. Used on the thread that made it.
/// </summary>
internal sealed class DownloadWatcher : IDisposable
{
    /// <summary>A file that has not grown for this long is left alone until it changes again.</summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromSeconds(60);

    private const int MostAtStart = 20;
    private static readonly string[] Unfinished = [".crdownload", ".part", ".partial", ".opdownload"];

    private sealed class Entry
    {
        internal required int Id;
        internal long Size;
        internal bool Growing;
        internal DateTimeOffset LookUntil, GrewAt;
    }

    private static int _ids;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<string, long?> _length;
    private readonly Dictionary<string, Entry> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _look;
    private FileSystemWatcher? _watcher;
    private int _run;

    internal DownloadWatcher(string folder, Func<DateTimeOffset>? now = null, Func<string, long?>? length = null)
    {
        _length = length ?? Length;
        Folder = folder;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _look = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = TimeSpan.FromSeconds(2) };
        _look.Tick += (_, _) =>
        {
            _look.Stop(); // not again until this one is done
            _ = Poll();
        };
    }

    internal string Folder { get; }

    /// <summary>The growing files appeared, grew, were renamed or left.</summary>
    internal event Action? Changed;

    internal IReadOnlyList<Download> Downloads =>
        [.. _files.Where(f => f.Value.Growing).Select(f => new Download(f.Value.Id, Path.GetFileNameWithoutExtension(f.Key), f.Value.Size))];

    /// <summary>Whether files are being looked at every two seconds.</summary>
    internal bool Polling => _look.IsEnabled;

    internal static bool IsUnfinished(string path) => Unfinished.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Starts watching, goes on after <see cref="Stop"/>, or looks again after lost events. A folder that is missing or cannot
    /// be read is not watched, and nothing in it counts any more.
    /// </summary>
    internal async Task Start()
    {
        var run = ++_run;
        var folder = Folder;
        // A redirected folder can be slow to answer: nothing on the disk is asked on the window thread.
        var found = await Task.Run(() => Newest(folder)?.ConvertAll(path => (Path: path, Size: _length(path))));
        if (run != _run) return;
        if (found is null)
        {
            _look.Stop();
            _watcher?.Dispose();
            _watcher = null;
            if (_files.Count == 0) return;
            _files.Clear();
            Changed?.Invoke();
            return;
        }

        // What was known before a pause is looked at again; what grew meanwhile is shown, what left is removed.
        foreach (var entry in _files.Values) (entry.LookUntil, entry.GrewAt) = (_now() + Quiet, _now());
        foreach (var (path, size) in found)
            if (size is { } known) _files.TryAdd(path, new Entry { Id = ++_ids, Size = known, LookUntil = _now() + Quiet });
        Watch();
        if (_files.Count > 0) await Poll();
    }

    internal void Stop()
    {
        _run++;
        _look.Stop();
        _watcher?.Dispose();
        _watcher = null;
    }

    public void Dispose() => Stop();

    private static List<string>? Newest(string folder)
    {
        try
        {
            if (folder.Length == 0 || !Directory.Exists(folder)) return null;
            return [.. new DirectoryInfo(folder).EnumerateFiles().Where(f => IsUnfinished(f.Name))
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(MostAtStart).Select(f => f.FullName)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    private void Watch()
    {
        _watcher?.Dispose();
        _watcher = null;
        try
        {
            var watcher = new FileSystemWatcher(Folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite };
            var run = _run;
            void Later(Func<Task> action) => _ui.BeginInvoke(() => { if (run == _run) _ = action(); });
            void Wrote(object sender, FileSystemEventArgs e) { if (IsUnfinished(e.FullPath)) Later(() => Saw(e.FullPath)); }
            watcher.Created += Wrote;
            watcher.Changed += Wrote;
            watcher.Deleted += (_, e) => { if (IsUnfinished(e.FullPath)) Later(() => Poll()); };
            watcher.Renamed += (_, e) => { if (IsUnfinished(e.FullPath) || IsUnfinished(e.OldFullPath)) Later(() => Moved(e.OldFullPath, e.FullPath)); };
            watcher.Error += (_, _) => Later(() => Failed());
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            AppLog.Write($"The Downloads folder cannot be watched: {ex.GetType().Name}");
        }
    }

    // Events were lost, or the folder itself is gone: looking again finds out which.
    internal Task Failed() => Start();

    /// <summary>A file was created or written to.</summary>
    internal async Task Saw(string path)
    {
        if (!IsUnfinished(path)) return;
        if (!_files.ContainsKey(path))
        {
            var run = _run;
            var size = await Task.Run(() => _length(path));
            if (run != _run || size is not { } known) return;
            _files.TryAdd(path, new Entry { Id = ++_ids, Size = known });
        }
        _files[path].LookUntil = _now() + Quiet;
        _look.Start();
    }

    /// <summary>A file was renamed: a download that got its name keeps its card, a finished one leaves.</summary>
    internal Task Moved(string from, string to)
    {
        if (!_files.Remove(from, out var entry)) return Saw(to);
        if (IsUnfinished(to)) _files[to] = entry;
        if (entry.Growing) Changed?.Invoke();
        return Task.CompletedTask;
    }

    internal async Task Poll()
    {
        var run = _run;
        var paths = _files.Keys.ToList();
        var sizes = await Task.Run(() => paths.ConvertAll(path => (Path: path, Size: _length(path))));
        if (run != _run) return;
        var now = _now();
        var changed = false;
        foreach (var (path, read) in sizes)
        {
            if (!_files.TryGetValue(path, out var entry)) continue; // renamed or removed meanwhile
            if (read is not { } size)
            {
                _files.Remove(path);
                changed |= entry.Growing;
                continue;
            }
            if (!entry.Growing && now >= entry.LookUntil) continue; // left alone: its old size shows growth later
            if (size > entry.Size)
            {
                (entry.Growing, entry.GrewAt, entry.LookUntil) = (true, now, now + Quiet);
                changed = true;
            }
            else if (entry.Growing && now - entry.GrewAt >= Quiet)
            {
                (entry.Growing, entry.LookUntil) = (false, now);
                changed = true;
            }
            entry.Size = size;
        }
        if (_files.Values.Any(e => e.Growing || now < e.LookUntil)) _look.Start();
        else _look.Stop();
        if (changed) Changed?.Invoke();
    }

    private static long? Length(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? file.Length : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>The island's cards for downloads. File names are shown only: the card's id is a number, and nothing is logged or saved.</summary>
internal static class DownloadCards
{
    internal const string Prefix = "download:";

    internal static WatchedCards Source { get; } = new(Prefix, Make);

    internal static void Show(LiveActivities board, IReadOnlyList<Download> downloads)
    {
        var cards = downloads.Select(d => new LiveActivity(Prefix + d.Id, "IconArrowDown", UiText.Format("LiveActivitiesDownload", d.Name), LiveActivities.Download)
        {
            Detail = "\u200E" + (d.Size <= 0 ? "0 KB" : WallpaperProbe.FormatSize(d.Size)) // "1.2 MB" also in Arabic
        }).ToList();
        foreach (var old in board.Cards.Where(c => c.Id.StartsWith(Prefix, StringComparison.Ordinal) && cards.All(n => n.Id != c.Id)))
            board.Remove(old.Id);
        foreach (var card in cards)
            if (board.Cards.FirstOrDefault(c => c.Id == card.Id) != card) board.Show(card);
    }

    private static (Action Watch, Action Pause) Make(LiveActivities board)
    {
        DownloadWatcher? watcher = null;
        void Changed() => Show(board, watcher!.Downloads);
        return (
            async () =>
            {
                // Asked each time: the folder can be moved while Dockhaven runs.
                var folder = MainWindow.DownloadsFolder();
                if (watcher?.Folder != folder)
                {
                    watcher?.Dispose();
                    watcher = new DownloadWatcher(folder);
                    watcher.Changed += Changed;
                    Show(board, []);
                }
                try { await watcher.Start(); }
                catch (Exception ex) { AppLog.Write($"The Downloads folder cannot be watched: {ex.GetType().Name}"); }
            },
            () => watcher?.Stop());
    }
}
