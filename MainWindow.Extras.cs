using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// The Downloads stack on the dock,
/// hiding the dock and bar while a full-screen app is in front, and giving memory back while idle.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan IdleBeforeTrim = TimeSpan.FromMinutes(2);

    private readonly DispatcherTimer _fullScreenWatch = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _memoryTrim = new(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMinutes(1) };
    private WidgetPopup? _downloadsPopup;
    private nint _extrasHandle;
    private bool _ownFullScreenHide;
    private uint _trimmedAtInput;

    private void InitializeExtras(HwndSource source)
    {
        _extrasHandle = source.Handle;
        UpdateStandby();
        ShowShortcutTips();
        PreviewKeyDown += (_, e) => { if (OnDockKey(e)) e.Handled = true; };
        Deactivated += (_, _) => EndDockKeyboard(restore: false);
        ControlCenter.OpenAppSettings = () => OpenSettings_Click(this, new RoutedEventArgs());
        ControlCenter.LayoutSource = () => _preferences.Current.ControlCenterLayout;
        ControlCenter.SaveLayout = layout => SavePreferences(_preferences.Current with { ControlCenterLayout = layout });
        _downloadsPopup = new WidgetPopup(DownloadsButton);
        _downloadsPopup.Closed += (_, _) => _autoHideController?.EvaluateState();
        AppGridWindow.PinToDock = (target, name) => AddShortcuts([target], name);
        AppGridWindow.IsPinned = target => _pinnedApps.Any(a => string.Equals(a.ExecutablePath, target, StringComparison.OrdinalIgnoreCase));
        // The app grid's icons are read once the desktop has settled, so its first opening is instant.
        var prewarm = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(20) };
        prewarm.Tick += (_, _) =>
        {
            prewarm.Stop();
            AppGridWindow.Prewarm();
        };
        if (!WeakPc.Active) prewarm.Start();

        _fullScreenWatch.Tick += (_, _) =>
        {
            var foreground = GetForegroundWindow();
            if (_windowTracker is null)
                SetFullScreenDecorationsPaused(NativeWindowTracker.IsExternalFullScreen(foreground));
            else if (!_windowTracker.FullScreenEventsAvailable)
                _windowTracker.QueueFullScreenRefresh();
            _replacementSession?.UpdateForeground(foreground); // a window can go full screen without changing the foreground
            UpdateFullScreenAwareness(foreground);
        };
        _fullScreenWatch.Start();
        if (_windowTracker is null)
            SetFullScreenDecorationsPaused(NativeWindowTracker.IsExternalFullScreen(GetForegroundWindow()));
        _memoryTrim.Tick += (_, _) => TrimMemoryWhenIdle();
        _memoryTrim.Start();
        // Start-up work (icons, widgets, the first layout) leaves a lot of memory that is never touched again.
        var startupTrim = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(45) };
        startupTrim.Tick += (_, _) =>
        {
            startupTrim.Stop();
            TrimMemory();
        };
        startupTrim.Start();
        OverlayWindow.AnyClosed += TrimMemory;
    }

    /// <summary>The shortcuts themselves belong to the app (<see cref="ShortcutHost"/>); only Standby's automatic start is the dock's.</summary>
    private void UpdateStandby() => StandbyHost.Apply(_preferences.Current.StandbyAuto);

    /// <summary>The tips that name a shortcut, with the keys as they are now.</summary>
    private void ShowShortcutTips()
    {
        var allApps = ShortcutActions.Tip("launcher", "HotkeysAllApps", UiText.Get("HotkeysAllAppsPlain"), _preferences.Current);
        System.Windows.Automation.AutomationProperties.SetName(AppGridButton, allApps);
        AppGridButton.ToolTip = allApps;
    }

    internal IReadOnlyList<(string Name, string Path)> PinnedPrograms() =>
        _pinnedApps.Where(app => System.IO.Path.IsPathFullyQualified(app.ExecutablePath))
            .Select(app => (app.Name, app.ExecutablePath)).ToList();

    private void AppGridButton_Click(object sender, RoutedEventArgs e) => AppGridWindow.Toggle();

    private void DisposeExtras()
    {
        _fullScreenWatch.Stop();
        _memoryTrim.Stop();
        OverlayWindow.AnyClosed -= TrimMemory;
        ControlCenter.OpenAppSettings = () => ((App)Application.Current).ShowSettings();
        ControlCenter.LayoutSource = () => null;
        ControlCenter.SaveLayout = _ => { };
        AppGridWindow.PinToDock = null;
        AppGridWindow.IsPinned = null;
        if (_extrasHandle != 0) StandbyHost.Apply(false);
        // Never leave a window off the screen when Dockhaven closes.
        BringBackForcedAside(activate: false);
        _downloadsPopup?.Close();
        foreach (var card in _folderStacks.Values) card.Close();
        _folderStacks.Clear();
        DisposeGroups();
        if (ControlCenter.IsCreated) ControlCenter.Shared.Close();
    }

    // ---- Full-screen apps ------------------------------------------------------------------

    /// <summary>
    /// Games, videos and presentations in full screen get the whole screen: the dock and the bar
    /// step aside until another window comes to the front. (The taskbar-replacement mode does
    /// this on its own.)
    /// </summary>
    private void UpdateFullScreenAwareness(nint foreground)
    {
        if (_replacementSession is not null)
        {
            // From here on the session follows full-screen apps. What was seen before it took over must not stay: a dock started while Windows
            // was "busy" (a reminder on screen is enough) kept its live glass off until the next start.
            if (!_ownFullScreenHide) return;
            _ownFullScreenHide = false;
            var covered = _replacementSession.FullScreenSuppressed;
            if (_extrasHandle != 0 && !covered) ShowWindow(_extrasHandle, 4 /* SW_SHOWNOACTIVATE */);
            OnFullScreenChanged(covered);
            RefreshDockGlass();
            return;
        }
        if (foreground == 0) return;
        GetWindowThreadProcessId(foreground, out var process);
        if (process == Environment.ProcessId) return;
        var fullScreen = FullScreen.AppInFront(); // Windows' own answer: a maximized window is not full screen
        if (fullScreen == _ownFullScreenHide) return;
        _ownFullScreenHide = fullScreen;
        if (_extrasHandle != 0) ShowWindow(_extrasHandle, fullScreen ? 0 /* SW_HIDE */ : 4 /* SW_SHOWNOACTIVATE */);
        OnFullScreenChanged(fullScreen);
    }

    // ---- Memory ----------------------------------------------------------------------------

    /// <summary>After a couple of idle minutes, hands unused memory back to Windows (once per idle spell).</summary>
    private void TrimMemoryWhenIdle()
    {
        var input = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref input) || input.Time == _trimmedAtInput) return;
        if (TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - input.Time)) < IdleBeforeTrim) return;
        if (EdgePanel.AnyOpen || _thumbnailPreview.IsVisible) return;
        _trimmedAtInput = input.Time;
        TrimMemory();
    }

    private static void TrimMemory()
    {
        GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        SetProcessWorkingSetSize(self.Handle, -1, -1);
    }

    // ---- Downloads stack -------------------------------------------------------------------

    private void DownloadsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_downloadsPopup is null) return;
        if (!_downloadsPopup.IsOpen) _downloadsPopup.SetContent(BuildDownloads(), 392);
        _downloadsPopup.Toggle();
    }

    private UIElement BuildDownloads()
    {
        var folder = DownloadsFolder();
        var root = new StackPanel();
        var open = Ui.Pill(UiText.Get("DownloadsOpenFolder"), (_, _) =>
        {
            _downloadsPopup?.Close();
            Ui.Open(folder);
        }, "IconFolderOpen");
        root.Children.Add(Ui.Header(UiText.Get("DownloadsTitle"), () => _downloadsPopup?.Close(), open));
        var files = Directory.Exists(folder)
            ? new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && !IsPartial(f.Name))
                .OrderByDescending(f => f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc)
                .Take(12).ToList()
            : [];
        if (files.Count == 0)
        {
            var empty = Ui.Text(UiText.Get("DownloadsEmpty"), 12, brushKey: "TextSecondary");
            empty.Margin = new Thickness(4, 10, 4, 10);
            root.Children.Add(empty);
            return root;
        }
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var file in files) grid.Children.Add(DownloadTile(file));
        root.Children.Add(grid);
        return root;
    }

    private FrameworkElement DownloadTile(FileSystemInfo file)
    {
        var icon = Ui.FileIcon(file.FullName, 44);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var name = Ui.Text(file.Name, 11);
        name.TextAlignment = TextAlignment.Center;
        name.TextWrapping = TextWrapping.Wrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.MaxHeight = 11 * 1.4 * 2;
        name.Margin = new Thickness(0, 5, 0, 0);
        var when = Ui.Text(Ui.Ago(file.CreationTime > file.LastWriteTime ? file.CreationTime : file.LastWriteTime), 10, brushKey: "TextSecondary");
        when.HorizontalAlignment = HorizontalAlignment.Center;
        var column = new StackPanel();
        column.Children.Add(icon);
        column.Children.Add(name);
        column.Children.Add(when);
        var button = new Button { Content = column, Padding = new Thickness(4, 8, 4, 6), Margin = new Thickness(2), ToolTip = file.FullName, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        button.SetResourceReference(StyleProperty, "WidgetTileButton");
        button.Height = double.NaN;
        button.Click += (_, _) =>
        {
            _downloadsPopup?.Close();
            Ui.Open(file.FullName);
        };
        FolderWidget.AttachDragOut(button, file.FullName);
        return button;
    }

    private static bool IsPartial(string name) =>
        name.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    internal static string DownloadsFolder()
    {
        if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var pointer) == 0 && pointer != 0)
        {
            try { return Marshal.PtrToStringUni(pointer) ?? ""; }
            finally { Marshal.FreeCoTaskMem(pointer); }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    // ---- Native ----------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)] private struct LastInputInfo { public uint Size; public uint Time; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public uint Size; public NativeRect Bounds; public NativeRect Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(nint process, nint minimum, nint maximum);
    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, nint token, out nint path);
}


