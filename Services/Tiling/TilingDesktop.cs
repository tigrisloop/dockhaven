using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Dockhaven.Services.Tiling;

internal sealed class TilingDesktop : ITilingDesktop
{
    private readonly SlideBackPc _windows = new();
    public IEnumerable<nint> Shown() => _windows.Shown();
    public uint Dpi(Display display) => Displays.MonitorDpi(display, 0);
    public bool Busy => SessionPause.Paused || FullScreen.AppInFront();
    public nint Dragged => NativeWindows.DraggedWindow();

    public TilingWindow? Read(nint window)
    {
        if (!CanTile(window) || VirtualDesktops.TryIsOnCurrent(window) != true || VirtualDesktops.DesktopOf(window) is not { } id
            || OnAllDesktops(id))
            return null;
        return new(Displays.MonitorFromWindow(window, 2 /* nearest */), id);
    }

    /// <summary>
    /// A window or app shown on all desktops has one of two fixed ids in place of a desktop's: it floats, or it would
    /// be laid out alone over every other tile.
    /// </summary>
    internal static bool OnAllDesktops(string desktop) =>
        desktop is "c2ddea6866f24cf982641bfd00fbbbac" or "bb64d5b74de34ab2a87cdb7601aea7dc";

    internal static bool CanTile(nint window)
    {
        var name = new StringBuilder(64);
        if (GetClassName(window, name, name.Capacity) == 0) return false;
        return IsAppWindow(GetWindowLong(window, -16 /* GWL_STYLE */), GetWindowLong(window, -20 /* GWL_EXSTYLE */),
            GetWindow(window, 4 /* GW_OWNER */) != 0, name.ToString());
    }

    internal static bool IsAppWindow(int style, int extendedStyle, bool owned, string className)
    {
        const int Caption = 0x00C00000, SizingBorder = 0x00040000, Child = 0x40000000;
        const int DialogFrame = 0x1, ToolWindow = 0x80, NoActivate = 0x08000000;
        return !owned && (style & (Caption | SizingBorder | Child)) == (Caption | SizingBorder)
            && (extendedStyle & (DialogFrame | ToolWindow | NoActivate)) == 0
            && className is not ("#32770" or "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    public IDisposable Watch(Action topology, Action state, Action<bool> sleep) =>
        new Notifications(Dispatcher.CurrentDispatcher, topology, state, sleep);

    private sealed class Notifications : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly Action _topology, _state;
        private readonly Action<bool> _sleep;
        private bool _disposed;

        internal Notifications(Dispatcher dispatcher, Action topology, Action state, Action<bool> sleep)
        {
            (_dispatcher, _topology, _state, _sleep) = (dispatcher, topology, state, sleep);
            SystemEvents.DisplaySettingsChanged += DisplayChanged;
            SystemEvents.PowerModeChanged += PowerChanged;
            SystemEvents.UserPreferenceChanged += PreferenceChanged;
            SessionPause.Changed += StateChanged;
        }

        private void Post(Action action) => _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed) action();
        });

        private void DisplayChanged(object? sender, EventArgs e) => Post(_topology);
        private void StateChanged() => Post(_state);
        // A dock or bar that reserves space changes the work area without a change of the displays.
        private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.Desktop) Post(_state);
        }
        private void PowerChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode is PowerModes.Suspend or PowerModes.Resume) Post(() => _sleep(e.Mode == PowerModes.Suspend));
        }

        public void Dispose()
        {
            _disposed = true;
            SessionPause.Changed -= StateChanged;
            SystemEvents.UserPreferenceChanged -= PreferenceChanged;
            SystemEvents.PowerModeChanged -= PowerChanged;
            SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        }
    }

    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int capacity);
}
