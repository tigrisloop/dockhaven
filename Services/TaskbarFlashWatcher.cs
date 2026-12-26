using System.Runtime.InteropServices;
using System.Windows.Interop;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// Hears apps flash their taskbar button and tells it once per request: a request is every flash of one window until it comes to
/// the front or closes. Nothing is registered until <see cref="Start"/>. Start and stop it on the interface thread.
/// </summary>
internal sealed class TaskbarFlashWatcher(Func<nint> foreground, Func<nint, nint> rootOwner, Func<nint, bool> register, Action<nint> deregister,
    WindowEvents events, Action<string> log) : IDisposable
{
    // HSHELL_WINDOWDESTROYED, and HSHELL_REDRAW with the high bit, which is HSHELL_FLASH.
    private const int Destroyed = 2, Flash = 0x8006;

    private readonly HashSet<nint> _open = [];
    private HwndSource? _window;
    private IDisposable? _foregroundHook;
    private int _message;

    internal static TaskbarFlashWatcher ForWindows() =>
        new(GetForegroundWindow, window => GetAncestor(window, 3 /* GA_ROOTOWNER */), RegisterShellHookWindow, window => DeregisterShellHookWindow(window), WindowEvents.Shared, AppLog.Write);

    internal event Action<nint>? Requested;

    /// <summary>Windows would not let Dockhaven listen; it is not asked again.</summary>
    internal bool Refused { get; private set; }

    internal bool Start()
    {
        if (Refused) return false;
        if (_window is not null) return true;
        _message = RegisterWindowMessage("SHELLHOOK");
        // A top-level window that is never shown: style 0 (no WS_VISIBLE) and WS_EX_TOOLWINDOW.
        var window = new HwndSource(new HwndSourceParameters("DockhavenFlash") { WindowStyle = 0, ExtendedWindowStyle = 0x80, Width = 0, Height = 0 });
        if (!register(window.Handle))
        {
            window.Dispose();
            Refused = true;
            log("Attention bounce: Windows refused the shell hook, so app flashes are not heard.");
            return false;
        }
        window.AddHook(Hook);
        _window = window;
        // Without this hook a window that was brought to the front would never ask again; the dock still works.
        _foregroundHook = events.Listen(WindowEvents.Foreground, WindowEvents.Foreground, e => CameToFront(e.Window));
        if (_foregroundHook is null) log("Attention bounce: Windows refused the foreground events.");
        return true;
    }

    internal void Stop()
    {
        _foregroundHook?.Dispose();
        _foregroundHook = null;
        if (_window is not null)
        {
            deregister(_window.Handle);
            _window.Dispose();
            _window = null;
        }
        _open.Clear();
    }

    public void Dispose() => Stop();

    /// <summary>One shell hook message.</summary>
    internal void Heard(int code, nint window)
    {
        if (code == Destroyed) _open.Remove(window);
        else if (code == Flash && window != 0 && window != foreground() && _open.Add(window)) Requested?.Invoke(window);
    }

    /// <summary>A dialog that comes to the front answers for the window it belongs to.</summary>
    internal void CameToFront(nint window)
    {
        _open.Remove(window);
        _open.Remove(rootOwner(window));
    }

    private nint Hook(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == _message) Heard((int)wParam, lParam);
        return 0;
    }

    /// <summary>Whether this dock icon stands for the window: its own app, or a group that holds the app.</summary>
    internal static bool Owns(string target, TrackedWindow window, IReadOnlyList<AppGroup>? groups) =>
        window.MatchesTarget(target) || Groups.Find(groups, Groups.IdOf(target))?.Members.Any(app => window.MatchesTarget(app.Target)) == true;

    /// <summary>The one icon of a dock that bounces for the window: its pin, else a pinned group that holds it, else its running icon.</summary>
    internal static T? IconFor<T>(TrackedWindow window, IEnumerable<T> pinned, IEnumerable<T> running, Func<T, string> target,
        IReadOnlyList<AppGroup>? groups, Func<string, bool>? alsoSame = null) where T : class
    {
        bool Same(T item) => window.MatchesTarget(target(item)) || alsoSame?.Invoke(target(item)) == true;
        return pinned.FirstOrDefault(Same) ?? pinned.FirstOrDefault(item => Owns(target(item), window, groups)) ?? running.FirstOrDefault(Same);
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RegisterShellHookWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeregisterShellHookWindow(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
}
