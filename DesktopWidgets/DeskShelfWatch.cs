using System.IO;
using Dockhaven.Services;

namespace Dockhaven.DesktopWidgets;

/// <summary>
/// The one watcher of a folder view. It tells, at most once per quiet spell, that names in the folder changed or that the
/// folder went away; while <c>hold</c> says so (a full-screen app, say) it waits with that. It reads nothing itself.
/// </summary>
internal sealed class DeskShelfWatch : IDisposable
{
    private static readonly TimeSpan DefaultQuiet = TimeSpan.FromSeconds(1);
    private readonly object _gate = new();
    private readonly Action _changed;
    private readonly Func<bool> _hold;
    private readonly TimeSpan _quiet;
    private readonly System.Threading.Timer _timer;
    private FileSystemWatcher? _watcher;
    private bool _pending, _disposed;

    internal DeskShelfWatch(string folder, Action changed, Func<bool> hold, Func<string, bool>? mayWatch = null, TimeSpan? quiet = null)
    {
        _changed = changed;
        _hold = hold;
        _quiet = quiet ?? DefaultQuiet;
        _timer = new System.Threading.Timer(_ => Tell());
        if (!(mayWatch ?? MayWatch)(folder)) return;
        FileSystemWatcher? watcher = null;
        try
        {
            // Names only: a download that is being written does not have the folder read again and again.
            watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
            watcher.Created += (_, _) => Note();
            watcher.Deleted += (_, _) => Note();
            watcher.Renamed += (_, _) => Note();
            // Too many changes to hold, or the folder or its disk is gone: no more watching; the next reading says which.
            watcher.Error += (_, _) =>
            {
                Stop();
                Note();
            };
            _watcher = watcher;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _watcher = null;
            watcher?.Dispose();
        }
    }

    internal bool Watching => _watcher is not null;

    /// <summary>
    /// Only a disk of this PC that stays in it: a watcher on one that can be unplugged would keep it from being removed safely,
    /// and one on a network drive costs traffic.
    /// </summary>
    internal static bool MayWatch(string folder)
    {
        if (!ShortcutPolicy.IsLocalFullPath(folder) || Path.GetPathRoot(folder) is not { Length: > 0 } root) return false;
        try { return new DriveInfo(root).DriveType == DriveType.Fixed && !FileNameIndex.MayGo(root); }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    private void Note()
    {
        lock (_gate)
        {
            if (_disposed || _pending) return;
            _pending = true;
            _timer.Change(_quiet, Timeout.InfiniteTimeSpan);
        }
    }

    private void Tell()
    {
        var held = _hold();
        lock (_gate)
        {
            if (_disposed) return;
            if (held)
            {
                _timer.Change(_quiet * 5, Timeout.InfiniteTimeSpan);
                return;
            }
            _pending = false;
        }
        _changed();
    }

    private void Stop() => Interlocked.Exchange(ref _watcher, null)?.Dispose();

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Dispose();
        }
        Stop();
    }
}
