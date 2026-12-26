using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>
/// Samples the pointer while hot corners are on and runs the action of a corner after the hold: often near a corner that has an
/// action, slowly elsewhere. The timer does not run while they are off.
/// </summary>
public sealed class HotCornerHost : IDisposable
{
    /// <summary>How close to a corner counts as near (screen pixels), and how often the pointer is read near it and elsewhere.</summary>
    private const int NearPixels = 200;
    private static readonly TimeSpan Often = TimeSpan.FromMilliseconds(50), Seldom = TimeSpan.FromMilliseconds(200);

    private readonly ApplicationPreferences _preferences;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = Seldom };
    private QuickNoteCorner? _tile;
    private readonly HotCornerEngine _engine = new();
    private Display[] _displays = [];
    private DateTime _displaysRead;
    private HotCornerSettings? _settings;

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }

    public HotCornerHost(ApplicationPreferences preferences)
    {
        _preferences = preferences;
        _timer.Tick += (_, _) => Tick();
        preferences.Changed += Sync;
        Sync(null, EventArgs.Empty);
    }

    private void Sync(object? sender, EventArgs args)
    {
        _settings = Live(_preferences.Current.HotCorners);
        if (_settings is { } settings)
        {
            _engine.Delay = TimeSpan.FromMilliseconds(settings.DelayMs);
            if (!_timer.IsEnabled) _timer.Start();
        }
        else
        {
            _engine.Step(Corner.None, true, DateTime.UtcNow);
            _timer.Stop();
        }
        if (_tile is { } tile && (_settings is null || ActionOf(_settings, tile.Corner) != QuickNoteCorner.Action)) CloseTile();
    }

    /// <summary>The cleaned settings while a corner can do something, else null: then no timer runs.</summary>
    internal static HotCornerSettings? Live(HotCornerSettings? saved) =>
        saved is { Enabled: true } && saved.Clean() is var clean
        && (clean.TopLeft, clean.TopRight, clean.BottomLeft, clean.BottomRight) != ("none", "none", "none", "none") ? clean : null;

    internal static bool IsNear(HotCornerSettings settings, int x, int y, int left, int top, int right, int bottom) =>
        ActionOf(settings, HotCornerEngine.Hit(x, y, left, top, right, bottom, NearPixels)) != "none";

    private void Tick()
    {
        if (_settings is not { } settings) return;
        if (SessionPause.Paused)
        {
            _engine.Pause();
            CloseTile();
            Pace(Seldom);
            return;
        }
        if (!GetCursorPos(out var point)) return;
        if (DateTime.UtcNow - _displaysRead > TimeSpan.FromSeconds(5)) { _displays = Displays.Read(); _displaysRead = DateTime.UtcNow; }
        var corner = Corner.None;
        var near = false;
        Display on = default;
        var screen = Int32Rect.Empty;
        foreach (var display in _displays)
        {
            if (!Displays.TryGetAreas(display.Handle, out var bounds, out _)) continue;
            if (point.X < bounds.X || point.X >= bounds.X + bounds.Width || point.Y < bounds.Y || point.Y >= bounds.Y + bounds.Height) continue;
            if (settings.OffDisplays?.Contains(display.Key) == true) break;
            (on, screen) = (display, bounds);
            corner = HotCornerEngine.Hit(point.X, point.Y, bounds.X, bounds.Y, bounds.X + bounds.Width, bounds.Y + bounds.Height, _engine.Size);
            near = IsNear(settings, point.X, point.Y, bounds.X, bounds.Y, bounds.X + bounds.Width, bounds.Y + bounds.Height);
            break;
        }
        if (_tile is { } shown) corner = QuickNoteCorner.Hit(shown.Corner, shown.Area, point.X, point.Y, corner);
        Pace(near || corner != Corner.None || _tile is not null ? Often : Seldom);
        // Asked only where it matters: nothing can fire or stand on the screen away from the corners.
        var fullScreen = corner != Corner.None && (NativeWindowTracker.IsExternalFullScreen(NativeWindowTracker.GetForegroundApplicationWindow())
            || _tile is not null && FullScreen.AppInFront());
        var pressed = (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;
        var fired = _engine.Step(corner, pressed || fullScreen, DateTime.UtcNow);
        if (fullScreen || _engine.Left != Corner.None) CloseTile();
        if (fired != Corner.None) RunAction(ActionOf(settings, fired), fired, on, screen);
    }

    private void Pace(TimeSpan interval)
    {
        // Setting the interval starts it over, so only when it changes.
        if (_timer.Interval != interval) _timer.Interval = interval;
    }

    /// <summary>Runs what a corner of a display holds. Quick Note lifts its tile there; every other action runs at once.</summary>
    private void RunAction(string action, Corner corner, Display display, Int32Rect screen)
    {
        if (action != QuickNoteCorner.Action)
        {
            RunAction(action);
            return;
        }
        // Games do not always look full screen to the size test, so Windows is asked as well.
        if (System.Windows.Application.Current is not App { FeatureDock: { } dock } || FullScreen.AppInFront()) return;
        CloseTile();
        _tile = new QuickNoteCorner(corner, screen, Displays.MonitorDpi(display, 0) / 96d, _preferences.Current.Animate, () =>
        {
            CloseTile();
            dock.NewQuickNote(corner, display);
        });
        _tile.Show();
    }

    private void CloseTile()
    {
        var tile = _tile;
        _tile = null;
        tile?.Close();
    }

    public static string ActionOf(HotCornerSettings settings, Corner corner) => corner switch
    {
        Corner.TopLeft => settings.TopLeft,
        Corner.TopRight => settings.TopRight,
        Corner.BottomLeft => settings.BottomLeft,
        Corner.BottomRight => settings.BottomRight,
        _ => "none"
    };

    /// <summary>Runs one of the hot corner actions by id: a row of <see cref="ShortcutActions"/>.</summary>
    public static void RunAction(string action)
    {
        try
        {
            ShortcutActions.Run(action);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or COMException)
        {
            AppLog.Write("Hot corner " + action + ": " + ex.Message);
        }
    }

    /// <summary>
    /// Show desktop, as Win+D does it: the message goes straight to Explorer's taskbar, which also works while the keys of a shortcut
    /// are still held. Without that taskbar, Win+D itself (Windows has no supported call for it).
    /// </summary>
    internal static void ShowDesktop()
    {
        if (TrayHost.FindExplorerTaskbar() is var taskbar and not 0 && PostMessage(taskbar, 0x0111 /* WM_COMMAND */, 407 /* toggle desktop */, 0))
            return;
        const byte win = 0x5B, d = 0x44;
        const uint up = 0x2;
        keybd_event(win, 0, 0, 0);
        keybd_event(d, 0, 0, 0);
        keybd_event(d, 0, up, 0);
        keybd_event(win, 0, up, 0);
    }

    public void Dispose()
    {
        _preferences.Changed -= Sync;
        _timer.Stop();
        CloseTile();
    }
}
