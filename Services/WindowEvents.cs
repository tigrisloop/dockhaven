using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>One window event, as Windows reports it.</summary>
internal readonly record struct WindowEvent(uint Kind, nint Window, int ObjectId, int ChildId);

/// <summary>
/// The one place that hears what windows do. One out-of-context WinEvent hook for each event range, set with its first
/// listener and removed with its last, so a feature that is off costs nothing.
/// Object events (0x8000 and up) are handed on for windows only, and not for child windows; a destroy or a hide is handed
/// on anyway, since a window that is going can no longer be asked what it was. System events are handed on as they are.
/// Windows delivers to the thread that set the hook: listen and dispose on the interface thread.
/// </summary>
internal sealed class WindowEvents(Func<uint, uint, WindowEvents.Callback, uint, nint> hook, Action<nint> unhook, Func<nint, nint> root)
{
    internal const uint Alert = 0x0002, Foreground = 0x0003, MoveSizeStart = 0x000A, MoveSizeEnd = 0x000B, MinimizeStart = 0x0016, MinimizeEnd = 0x0017,
        Create = 0x8000, Destroy = 0x8001, Show = 0x8002, Hide = 0x8003, StateChange = 0x800A, LocationChange = 0x800B, NameChange = 0x800C, Cloaked = 0x8017, Uncloaked = 0x8018;
    private const uint SkipOwnProcess = 0x0002; // WINEVENT_SKIPOWNPROCESS; WINEVENT_OUTOFCONTEXT is 0

    internal delegate void Callback(nint hook, uint kind, nint window, int objectId, int childId, uint thread, uint time);

    internal static WindowEvents Shared { get; } = new(
        (first, last, callback, flags) => SetWinEventHook(first, last, 0, callback, 0, 0, flags),
        handle => UnhookWinEvent(handle),
        window => GetAncestor(window, 2 /* GA_ROOT */));

    private readonly Dictionary<(uint First, uint Last, bool OwnProcess), Range> _ranges = [];

    /// <summary>Hears the events from <paramref name="first"/> to <paramref name="last"/> until disposed; null when Windows refuses the hook.</summary>
    internal IDisposable? Listen(uint first, uint last, Action<WindowEvent> handler, bool ownProcess = false)
    {
        var key = (first, last, ownProcess);
        if (!_ranges.TryGetValue(key, out var range))
        {
            _ranges[key] = range = new Range();
            range.Callback = (_, kind, window, objectId, childId, _, _) => Raise(range, new(kind, window, objectId, childId));
        }
        if (range.Handle == 0 && (range.Handle = hook(first, last, range.Callback, ownProcess ? 0 : SkipOwnProcess)) == 0) return null;
        var listener = new Listener(this, key, handler);
        range.Listeners.Add(listener);
        return listener;
    }

    private void Raise(Range range, WindowEvent e)
    {
        if (e.Kind >= Create)
        {
            if (e.Window == 0 || e.ObjectId != 0 /* OBJID_WINDOW */ || e.ChildId != 0) return;
            if (e.Kind is not (Destroy or Hide) && root(e.Window) is var top && top != 0 && top != e.Window) return;
        }
        foreach (var listener in range.Listeners.ToArray())
        {
            if (!range.Listeners.Contains(listener)) continue; // disposed by the listener before it
            // Windows calls this straight from the message loop, past the app's own guard for errors (DispatcherUnhandledException): an
            // access refused by some window in front closed the whole dock.
            try { listener.Handler(e); }
            catch (Exception ex) when (App.IsRecoverable(ex)) { AppLog.Write($"Window event {e.Kind:X} skipped, {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    private void Remove(Listener listener)
    {
        if (!_ranges.TryGetValue(listener.Key, out var range) || !range.Listeners.Remove(listener) || range.Listeners.Count > 0) return;
        unhook(range.Handle);
        range.Handle = 0;
    }

    private sealed class Range
    {
        internal nint Handle;
        internal Callback Callback = null!; // kept for good: an event already on its way must not find it collected
        internal readonly List<Listener> Listeners = [];
    }

    private sealed class Listener(WindowEvents owner, (uint, uint, bool) key, Action<WindowEvent> handler) : IDisposable
    {
        internal (uint, uint, bool) Key => key;
        internal Action<WindowEvent> Handler => handler;
        public void Dispose() => owner.Remove(this);
    }

    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, Callback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
}
