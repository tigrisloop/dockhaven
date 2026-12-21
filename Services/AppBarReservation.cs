using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>
/// The one helper that makes maximized windows stop at a dock: it registers the dock's window as a Windows "appbar" and reserves a strip
/// along one edge of its own display, so the work area of that display shrinks (the other displays are not touched). It is used by the
/// docks on extra displays and by the top bar. While the dock hides itself (auto-hide) or is not shown, nothing is reserved.
/// It follows size, edge, DPI, display changes, Explorer restarts (the "TaskbarCreated" message) and sleep, and gives the strip back
/// when it is disposed, when the window closes, or when the program ends (a crashed program's strip is dropped by Windows with its window).
/// </summary>
internal sealed class AppBarReservation : IDisposable
{
    /// <summary>What to reserve: the edge, the display's full area and the strip's depth, all in screen pixels.</summary>
    internal readonly record struct Spec(Edge Edge, Int32Rect Monitor, int Depth);

    private const uint New = 0, Remove = 1, QueryPos = 2, SetPos = 3;
    private const uint NotifyPosChanged = 1;
    private const int WmDisplayChange = 0x007E, WmDpiChanged = 0x02E0, WmSettingChange = 0x001A;
    private static readonly uint CallbackMessage = 0x8000 + 0x61;

    private readonly Window _window;
    private readonly Func<Spec?> _spec;
    private HwndSource? _source;
    private bool _registered, _disposed;
    private uint _taskbarCreated;
    private readonly DispatcherTimer _later = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };

    /// <summary>The strip as Windows settled it (screen pixels), or null while nothing is reserved.</summary>
    internal Int32Rect? Reserved { get; private set; }

    /// <summary>Raised on the UI thread when the strip moved or appeared or went away on its own (a display, DPI, sleep or another bar changed it): the owner places its window again.</summary>
    internal event Action? Changed;

    internal AppBarReservation(Window window, Func<Spec?> spec)
    {
        _window = window;
        _spec = spec;
        _later.Tick += (_, _) => { _later.Stop(); Update(notify: true); };
        window.Closed += (_, _) => Dispose();
    }

    /// <summary>The strip along <paramref name="edge"/> of <paramref name="monitor"/>, <paramref name="depth"/> deep (pure, tested).</summary>
    internal static (int Left, int Top, int Right, int Bottom) Strip(Edge edge, Int32Rect monitor, int depth)
    {
        depth = Math.Clamp(depth, 0, edge is Edge.Left or Edge.Right ? monitor.Width : monitor.Height);
        var (left, top, right, bottom) = (monitor.X, monitor.Y, monitor.X + monitor.Width, monitor.Y + monitor.Height);
        return edge switch
        {
            Edge.Top => (left, top, right, top + depth),
            Edge.Left => (left, top, left + depth, bottom),
            Edge.Right => (right - depth, top, right, bottom),
            _ => (left, bottom - depth, right, bottom)
        };
    }

    /// <summary>The same strip once Windows has moved it clear of other bars: only the depth is kept and the outer side stays where Windows put it (pure, tested).</summary>
    internal static (int Left, int Top, int Right, int Bottom) Settle(Edge edge, (int Left, int Top, int Right, int Bottom) queried, int depth) => edge switch
    {
        Edge.Top => (queried.Left, queried.Top, queried.Right, queried.Top + depth),
        Edge.Left => (queried.Left, queried.Top, queried.Left + depth, queried.Bottom),
        Edge.Right => (queried.Right - depth, queried.Top, queried.Right, queried.Bottom),
        _ => (queried.Left, queried.Bottom - depth, queried.Right, queried.Bottom)
    };

    /// <summary>A dock reserves its strip only while it is shown and not hiding itself.</summary>
    internal static bool ShouldReserve(bool autoHide, bool shown) => shown && !autoHide;

    // Remembered while the window lives: when it closes, the handle can no longer be asked for, but the strip must still be given back by it.
    private nint _handle;

    private nint Handle => _handle != 0 ? _handle : _handle = _source?.Handle ?? new WindowInteropHelper(_window).Handle;

    /// <summary>Reserves, moves or gives back the strip, as the spec says now. Call after every change of size, edge, display or visibility.</summary>
    internal void Update(bool notify = false)
    {
        if (_disposed || Handle == 0) return;
        var before = Reserved;
        Place();
        if (notify && before != Reserved) Changed?.Invoke();
    }

    private void Place()
    {
        Hook();
        var spec = _spec();
        if (spec is not { Depth: > 0 } wanted)
        {
            Release();
            return;
        }
        using var explorer = new TrayHost.ExplorerAppBarScope();
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>(), Window = Handle, CallbackMessage = CallbackMessage, Edge = AbEdge(wanted.Edge) };
        if (!_registered)
        {
            if (SHAppBarMessage(New, ref data) == 0)
            {
                // Windows refuses a second ABM_NEW for a window that is still registered (after sleep, say): remove it, then register once more.
                SHAppBarMessage(Remove, ref data);
                if (SHAppBarMessage(New, ref data) == 0) { AppLog.Write("Dock appbar could not be registered."); return; }
            }
            _registered = true;
            Listen(true);
        }
        var strip = Strip(wanted.Edge, wanted.Monitor, wanted.Depth);
        data.Rect = new NativeRect { Left = strip.Left, Top = strip.Top, Right = strip.Right, Bottom = strip.Bottom };
        SHAppBarMessage(QueryPos, ref data);
        var settled = Settle(wanted.Edge, (data.Rect.Left, data.Rect.Top, data.Rect.Right, data.Rect.Bottom), wanted.Depth);
        data.Rect = new NativeRect { Left = settled.Left, Top = settled.Top, Right = settled.Right, Bottom = settled.Bottom };
        SHAppBarMessage(SetPos, ref data);
        Reserved = new Int32Rect(settled.Left, settled.Top, settled.Right - settled.Left, settled.Bottom - settled.Top);
    }

    private void Release()
    {
        Reserved = null;
        if (!_registered)
        {
            Listen(false);
            return;
        }
        using var explorer = new TrayHost.ExplorerAppBarScope();
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>(), Window = Handle };
        SHAppBarMessage(Remove, ref data);
        _registered = false;
        Listen(false);
    }

    private bool _listening;

    /// <summary>The system-wide display and power listeners exist only while a strip is held: a dock that reserves nothing (auto-hide) has no use for them.</summary>
    private void Listen(bool on)
    {
        if (_listening == on) return;
        _listening = on;
        if (on)
        {
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.PowerModeChanged += OnPower;
        }
        else
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.PowerModeChanged -= OnPower;
        }
    }

    private void Hook()
    {
        if (_source is not null) return;
        _source = HwndSource.FromHwnd(new WindowInteropHelper(_window).Handle);
        if (_source is null) return;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        _source.AddHook(Message);
    }

    private nint Message(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == CallbackMessage && (uint)wParam == NotifyPosChanged) Later();
        else if (_taskbarCreated != 0 && (uint)message == _taskbarCreated) { _registered = false; Later(); }   // Explorer started again: its list of appbars is empty (nothing to remove)
        else if (message is WmDisplayChange or WmDpiChanged or WmSettingChange) Later();
        return 0;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => _window.Dispatcher.BeginInvoke(Later);

    private void OnPower(object sender, PowerModeChangedEventArgs e)
    {
        // After sleep Windows normally still has the registration: give it back first, so the next ABM_NEW is not refused as a second one.
        if (e.Mode == PowerModes.Resume) _window.Dispatcher.BeginInvoke(() => { Release(); Later(); });
    }

    /// <summary>One update shortly after a burst of messages (the displays settle a moment after they change).</summary>
    private void Later()
    {
        _later.Stop();
        _later.Start();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Listen(false);
        _later.Stop();
        try { Release(); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { AppLog.Write($"Dock appbar release: {ex.Message}"); }
        _source?.RemoveHook(Message);
        _disposed = true;
    }

    private static uint AbEdge(Edge edge) => edge switch { Edge.Left => 0u, Edge.Top => 1u, Edge.Right => 2u, _ => 3u };

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData { public int Size; public nint Window; public uint CallbackMessage, Edge; public NativeRect Rect; public nint Param; }

    [DllImport("shell32.dll")] private static extern nint SHAppBarMessage(uint message, ref AppBarData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
}
