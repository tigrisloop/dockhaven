using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Controls;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>Picture in picture: one host for both docks, made when first asked for. It does nothing until a window is pinned.</summary>
public partial class App
{
    private PipHost? _pips;

    internal PipHost Pips => _pips ??= new(WindowEvents.Shared, new PipSystem(this));

    /// <summary>The dock menus' item, for the window of the icon (0: none).</summary>
    internal void AddPipMenu(ContextMenu menu, nint window) => PipMenu.Add(menu, window, Pips, ChoosePipArea);

    /// <summary>Lets the person drag over the window and pins that part.</summary>
    internal async void ChoosePipArea(nint source)
    {
        if (Pips.Find(source) is null && Pips.Items.Count >= PipHost.Limit)
        {
            Pips.Open(source); // says why not
            return;
        }
        NativeWindowTracker.Activate(source); // what is dragged over must be in sight
        if (await ScreenCapture.PickAreaAsync(UiText.Get("Pip_AreaHint"), delayMs: 350) is not { } chosen) return;
        if (PipGeometry.Share(chosen, Displays.Bounds(source), Displays.VisibleBounds(source)) is not { } share)
        {
            Ui.ShowHud("IconPin", UiText.Get("Pip_AreaOutside"));
            return;
        }
        if (Pips.Open(source) is { } view) view.Area = share;
    }

    private sealed class PipSystem(App app) : IPipSystem
    {
        public bool Exists(nint window) => IsWindow(window);
        public bool Minimized(nint window) => IsIconic(window);
        public bool Shown(nint window) => IsWindowVisible(window);
        public bool Paused => SessionPause.Paused;
        public bool FullScreen => app.FullScreenAppInFront();
        public void Report(string key, string? title) => Ui.ShowHud("IconPin", title is null ? UiText.Get(key) : UiText.Format(key, title));

        public void Later(Action action) => app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, action);

        public IDisposable WatchPause(Action changed)
        {
            void Later() => app.Dispatcher.BeginInvoke(changed); // raised on another thread
            SessionPause.Changed += Later;
            return new Off(() => SessionPause.Changed -= Later);
        }

        public IPipView? Create(nint source, PipCorner corner)
        {
            GetWindowThreadProcessId(source, out var process);
            if (process == Environment.ProcessId) return null; // Dockhaven's own windows
            var title = new StringBuilder(128);
            GetWindowText(source, title, title.Capacity);
            PipWindow window = null!;
            window = new PipWindow(source, title.ToString(), corner, menu => PipMenu.Options(menu.Items, window, app.Pips, app.ChoosePipArea));
            if (window.Prepare()) return window;
            window.Close();
            return null;
        }

        private sealed class Off(Action off) : IDisposable { public void Dispose() => off(); }
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int most);
}
