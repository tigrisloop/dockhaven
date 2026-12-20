using System.Runtime.InteropServices;
using System.Windows.Threading;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>Samples the pointer every 50 ms while hot corners are on and runs the action of a corner after the hold. The timer does not run while they are off.</summary>
public sealed class HotCornerHost : IDisposable
{
    private readonly ApplicationPreferences _preferences;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly HotCornerEngine _engine = new();
    private Display[] _displays = [];
    private DateTime _displaysRead;
    private HotCornerSettings? _settings;

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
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
        _settings = _preferences.Current.HotCorners is { Enabled: true } on ? on.Clean() : null;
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
    }

    private void Tick()
    {
        if (_settings is not { } settings) return;
        if (SessionPause.Paused)
        {
            _engine.Step(Corner.None, true, DateTime.UtcNow);
            return;
        }
        if (!GetCursorPos(out var point)) return;
        if (DateTime.UtcNow - _displaysRead > TimeSpan.FromSeconds(5)) { _displays = Displays.Read(); _displaysRead = DateTime.UtcNow; }
        var corner = Corner.None;
        foreach (var display in _displays)
        {
            if (!Displays.TryGetAreas(display.Handle, out var bounds, out _)) continue;
            var hit = HotCornerEngine.Hit(point.X, point.Y, bounds.X, bounds.Y, bounds.X + bounds.Width, bounds.Y + bounds.Height, _engine.Size);
            if (hit == Corner.None) continue;
            if (settings.OffDisplays?.Contains(display.Key) != true) corner = hit;
            break;
        }
        var blocked = (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0
            || NativeWindowTracker.IsExternalFullScreen(NativeWindowTracker.GetForegroundApplicationWindow());
        var fired = _engine.Step(corner, blocked, DateTime.UtcNow);
        if (fired != Corner.None) Run(ActionOf(settings, fired));
    }

    public static string ActionOf(HotCornerSettings settings, Corner corner) => corner switch
    {
        Corner.TopLeft => settings.TopLeft,
        Corner.TopRight => settings.TopRight,
        Corner.BottomLeft => settings.BottomLeft,
        Corner.BottomRight => settings.BottomRight,
        _ => "none"
    };

    private static void Run(string action) => RunAction(action);

    /// <summary>Runs one of the hot corner actions by id.</summary>
    public static void RunAction(string action)
    {
        var app = (App)System.Windows.Application.Current;
        try
        {
            switch (action)
            {
                case "launcher": AppGridWindow.Toggle(); break;
                case "quicksearch": QuickSearchWindow.Toggle(); break;
                case "overview": WindowOverviewWindow.Toggle(app.Tracker?.Snapshot ?? []); break;
                case "desktops": DesktopsOverviewWindow.Toggle(app.Tracker?.Snapshot ?? []); break;
                case "showdesktop": ShowDesktop(); break;
                case "lock": WindowsCommands.Run(WindowsCommands.All.First(c => c.Id == SystemCommandId.Lock)); break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or COMException)
        {
            AppLog.Write("Hot corner " + action + ": " + ex.Message);
        }
    }

    /// <summary>Win+D, the same as the taskbar's show-desktop (Windows has no other supported call for it).</summary>
    private static void ShowDesktop()
    {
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
    }
}
