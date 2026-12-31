using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

public partial class MainWindow : Window
{
    private const int GwlExStyle = -20;
    private const long WsExAppWindow = 0x00040000;
    private const long WsExToolWindow = 0x00000080;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private readonly ObservableCollection<DockApp> _pinnedApps = [];
    private readonly ObservableCollection<DockApp> _runningApps = [];
    private readonly ObservableCollection<DockApp> _recentApps = [];
    private readonly HashSet<string> _exitingRunningPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly ApplicationPreferences _preferences;
    private SettingsWindow? _settingsWindow;
    private readonly ApplicationJumpListService _jumpLists = new();
    private CancellationTokenSource? _jumpListLoad;
    private long? _jumpListSession;
    private readonly DispatcherTimer _previewCloseTimer;
    // The window preview opens only after the pointer rests on a tile this long (moving on to the next tile while a
    // preview is up switches at once).
    private readonly DispatcherTimer _previewOpenTimer;
    private Button? _previewPending;
    private readonly WindowThumbnailPreview _thumbnailPreview;
    private readonly GenieAnimator _genie = new();
    private DateTime _suppressPreviewsUntil;
    private readonly Dictionary<string, nint> _lastSelectedWindows = new(StringComparer.OrdinalIgnoreCase);
    private DockPosition _dockPosition = DockPosition.Left;
    private NativeWindowTracker? _windowTracker;
    private TaskbarReplacementSession? _replacementSession;
    private HwndSource? _source;
    private nint _foregroundWindow;
    private readonly List<FrameworkElement> _magnifiedIcons = [];
    private readonly List<Button> _magnifiedButtons = [];
    private double _baseSurfaceWidth = double.NaN;
    private double _tileSizeForHeight = 42;
    private ContextMenu? _openContextMenu;
    private bool _contextTargetWasForeground;
    private Size _dockArea;
    private bool _dockRefitQueued;
    private bool _panelOnTopBar; // the panel standing (or about to stand) on something grows out of the top bar, not the dock
    private bool _holdDockUp = false; // debug sweeps: the dock stays up to be photographed
    private nint? _foregroundAtAppPress;
    private uint _taskbarCreatedMessage;
    private Point _dragStartPoint;
    private DockApp? _draggedApp;
    private DockAutoHideController? _autoHideController;
    private readonly WidgetBar _widgetBar = new();
    private double _iconSizeForHeight = 42;

    public MainWindow() : this(((App)Application.Current).FeaturePreferences) { }

    internal MainWindow(ApplicationPreferences preferences)
    {
        _preferences = preferences;
        InitializeComponent();
        ShowActivated = false;   // it appears at sign-in, after an update or a new look: the keyboard stays with the app in front
        Services.MinimizeGuard.Watch(this, () => { PositionDock(); _replacementSession?.RefreshPosition(); });
        var allAppsMenu = AppGridWindow.DockShortcutMenu();
        allAppsMenu.Opened += DockContextMenu_Opened;
        allAppsMenu.Closed += DockContextMenu_Closed;
        AppGridButton.ContextMenu = allAppsMenu;
        ApplyDockEffects();
        PinnedApps.ItemsSource = _pinnedApps;
        RunningApps.ItemsSource = _runningApps;
        RecentAppsList.ItemsSource = _recentApps;
        _thumbnailPreview = new WindowThumbnailPreview((Style)FindResource("PreviewCloseButton"));
        _previewCloseTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _previewCloseTimer.Tick += PreviewCloseTimer_Tick;
        _previewOpenTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromMilliseconds(500) };
        _previewOpenTimer.Tick += (_, _) =>
        {
            _previewOpenTimer.Stop();
            if (_previewPending is { IsMouseOver: true } pending) ShowPreviewFor(pending);
            _previewPending = null;
        };
        _thumbnailPreview.PointerEntered += ThumbnailPreview_PointerEntered;
        _thumbnailPreview.PointerLeft += ThumbnailPreview_PointerLeft;
        _thumbnailPreview.PreviewClicked += ThumbnailPreview_PreviewClicked;
        _thumbnailPreview.CloseRequested += ThumbnailPreview_CloseRequested;
        _dockPosition = _preferences.Current.Position;
        Lyrics.Enabled = LyricsConsent.Allowed(_preferences.Current);
        PowerSaver.Start(Dispatcher);
        DesktopWallpaper.Start(() => _preferences.Current);
        Dispatcher.BeginInvoke(() =>
        {
            if (_source is not null) DesktopWallpaper.Apply(_preferences.Current);
        }, DispatcherPriority.ApplicationIdle);
        PowerSaver.Configure(_preferences.Current.BatterySaver, _preferences.Current.BatterySaverAuto);
        PowerSaver.Changed += PowerSaver_Changed;
        SessionPause.Changed += SessionPause_Changed;
        _thumbnailPreview.AnimationsEnabled = _preferences.Current.Animate;
        ApplyMagnifyPreference();
        _preferences.Changed += Preferences_Changed;
        SystemParameters.StaticPropertyChanged += SystemParameters_Changed;
        RefreshCustomIcons(); // the Start, All apps and Notifications pictures: nothing changes the settings at start-up
        LoadPinnedApps(_preferences.Current.PinOrder);
        PlaceRunningAppsSection();
        _runningApps.CollectionChanged += (_, _) => UpdateRunningAppsDivider();
        _widgetBar.LayoutInvalidated += WidgetBar_LayoutInvalidated;
        _widgetBar.WidgetExpanding += (_, on) =>
        {
            if (!WidgetsInDock) return;
            // Opening out: the widgets keep their width and clip what is pushed past the dock's end.
            WidgetHost.Width = on ? WidgetHost.ActualWidth : double.NaN;
            WidgetHost.ClipToBounds = on;
        };
        WidgetHost.SizeChanged += (_, e) =>
        {
            if (!WidgetsInDock || Math.Abs(e.NewSize.Width - e.PreviousSize.Width) < 0.5 || _dockRefitQueued) return;
            _dockRefitQueued = true;
            Dispatcher.BeginInvoke(() =>
            {
                _dockRefitQueued = false;
                if (!WidgetsInDock) return;
                ResizeDockToContent();
                _replacementSession?.RefreshPosition();
            }, System.Windows.Threading.DispatcherPriority.Background);
        };
        _widgetBar.SettingsRequested += WidgetBar_SettingsRequested;
        _widgetBar.SettingsEdited += WidgetBar_SettingsEdited;
        _widgetBar.AddRequested += WidgetBar_AddRequested;
        _widgetBar.EditingChanged += WidgetBar_EditingChanged;
        _widgetBar.Apply(_preferences.Current.WidgetOptions);
        if (_preferences.LoadError is not null)
        {
            ShowStatus(_preferences.LoadError);
        }

        PositionDock();
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var source = (HwndSource?)PresentationSource.FromVisual(this);
        if (source is null)
        {
            ShowStatus("Dock penceresi Windows'a bağlanamadı.");
            return;
        }

        _source = source;
        _source.AddHook(WindowProc);
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        // The apps running in the background (their notification-area icons) are gathered for the dock.

        WatchDesktopWhileStarting();
        if (!ExcludeFromTaskSwitcher(source.Handle))
        {
            ShowStatus("Dockhaven Alt+Tab listesinden çıkarılamadı.");
        }

        _windowTracker = new NativeWindowTracker(Dispatcher);
        _windowTracker.WindowsChanged += WindowTracker_WindowsChanged;
        _windowTracker.ForegroundWindowChanged += WindowTracker_ForegroundWindowChanged;
        if (Application.Current is App { Placement: { } placement }) placement.RulesChanged += AppRulesChanged;
        _windowTracker.ForegroundFullScreenChanged += SetFullScreenDecorationsPaused;
        try
        {
            _windowTracker.Start(source.Handle);
            _windowTracker.TrackOtherDesktops(!_preferences.Current.CurrentDesktopOnly);
            UpdateCaptionMinimizeHook();
            if (!_windowTracker.NotificationsAvailable)
            {
                ShowStatus("Windows uygulama bildirimlerini dinleyemedi; bildirim rozeti kullanılamıyor.");
            }
        }
        catch (InvalidOperationException ex)
        {
            ShowStatus(ex.Message);
            _windowTracker.Dispose();
            _windowTracker = null;
        }

        InitializeTopBar();
        InitializeDesktopWidgets();
        InitializeNotifications();
        InitializeExtras(source);

        _autoHideController = new DockAutoHideController(
            this,
            source.Handle,
            DockSurfaceTranslate,
            DockSurface,
            () => _holdDockUp || (_openContextMenu?.IsOpen == true) || _thumbnailPreview.IsVisible || _draggedApp is not null || (_settingsWindow?.IsVisible == true) || _genie.IsBusy
                || NotificationCenterOpen || _downloadsPopup?.IsOpen == true || _widgetBar.IsAnyPopupOpen);
        // A widget card or the AI strip was open past the dock's edge: once it closes the dock may hide again.
        Widgets.WidgetPopup.AnyClosed += WidgetPopupClosed;
        _autoHideController.SetMode(_preferences.Current.AutoHide);
        _autoHideController.WindowBehindChanged += RefreshDockGlass;
        AttachHudToAutoHide();
        ApplyAutoHideHitArea();

        ApplyDockEdge();
        if (((App)Application.Current).Prefs.ReplaceTaskbar) StartReplacementMode();
        ApplyAltTab();
    }

    private void PositionDock()
    {
        if (_replacementSession?.IsActive == true)
        {
            return;
        }

        ResizeDockToContent();
        ApplyDockAlignment();
        SyncDockStrip();
        var workArea = DockWorkArea();
        if (Services.DockGeometry.Vertical)
        {
            Width = Math.Min(workArea.Width, (double)FindResource("DockWindowHeight"));
            Top = workArea.Top;
            Height = workArea.Height;
            Left = Edge == Models.DockEdge.Left ? workArea.Left : workArea.Right - Width;
            return;
        }
        Height = Math.Min(workArea.Height, (double)FindResource("DockWindowHeight"));
        Left = _dockPosition switch
        {
            DockPosition.Left => workArea.Left,
            DockPosition.Center => workArea.Left + (workArea.Width - Width) / 2,
            DockPosition.Right => workArea.Right - Width,
            _ => workArea.Left
        };
        Top = Edge == Models.DockEdge.Top ? workArea.Top : Math.Max(workArea.Top, workArea.Bottom - Height);
    }

    // True while the dock should stand in for the Windows taskbar (false after the taskbar was given back).
    private bool _replacementWanted;
    private System.Windows.Threading.DispatcherTimer? _taskbarWait;

    internal void StartReplacementMode()
    {
        var source = _source;
        if (source is null)
        {
            ShowStatus("Dock penceresi hazır olmadan görev çubuğu modu açılamaz.");
            return;
        }
        if (_replacementSession is not null) return;
        _replacementWanted = true;
        // Started by the sign-in task, the dock can be up before Explorer has made its taskbar. It waits for it
        // (Explorer's TaskbarCreated also starts it) instead of failing once and leaving both bars on screen.
        if (TrayHost.FindExplorerTaskbar() == 0)
        {
            PositionDock();
            if (_taskbarWait is null)
            {
                var started = DateTime.UtcNow;
                _taskbarWait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _taskbarWait.Tick += (_, _) =>
                {
                    var found = TrayHost.FindExplorerTaskbar() != 0;
                    if (!found && DateTime.UtcNow - started < TimeSpan.FromMinutes(2)) return;
                    _taskbarWait?.Stop();
                    _taskbarWait = null;
                    if (_replacementSession is null && _replacementWanted)
                    {
                        if (found) StartReplacementMode();
                        else ShowStatus("Windows görev çubuğu bulunamadı; dock onun yerine geçemedi.");
                    }
                };
                _taskbarWait.Start();
            }
            return;
        }

        ResizeDockToContent();
        ApplyDockAlignment();
        var session = new TaskbarReplacementSession(this, source.Handle, () => DockSurface.Height + DockSurface.Margin.Bottom) { Edge = Edge };
        session.OperationFailed += ShowStatus;
        session.LayoutChanged += ApplyTaskbarLayout;
        session.FullScreenChanged += OnFullScreenChanged;
        _replacementSession = session;
        _dockStrip?.Update(); // the session reserves from here on: the dock's own strip goes back
        try
        {
            // Set the mode first so Start() applies the matching Explorer taskbar state right away.
            session.UpdateAutoHide(_preferences.Current.AutoHide != AutoHideMode.Disabled);
            session.Start();
            TrayHost.Shared.Start();
            session.UpdateAutoHide(_preferences.Current.AutoHide != AutoHideMode.Disabled);
        }
        catch (InvalidOperationException ex)
        {
            session.Dispose();
            if (!session.IsActive) _replacementSession = null;
            PositionDock();
            ShowStatus(ex.Message);
        }
        ApplyNumberKeys();
    }

    private IntPtr WindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x007E /* WM_DISPLAYCHANGE */ || (message == 0x001A /* WM_SETTINGCHANGE */ && wParam == 0x002F /* SPI_SETWORKAREA */))
            _windowTracker?.QueueFullScreenRefresh();

        if (_taskbarCreatedMessage != 0 && unchecked((uint)message) == _taskbarCreatedMessage)
        {
            handled = true;
            // Explorer made its taskbar (again). A dock that could not take over yet does so now.
            if (_replacementSession is null && _replacementWanted && _taskbarWait is null) StartReplacementMode();
            else _replacementSession?.HandleTaskbarCreated();
            _deskWidgets?.Reattach();
            TrayHost.Shared.ExplorerRestarted();
            // A restarted Explorer shows its desktop icons again; the clean desktop is checked once more.
            WatchDesktopWhileStarting();
            return IntPtr.Zero;
        }

        // Keep the application's foreground state intact until the dock command runs.
        if (message == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }

        if (_replacementSession?.HandleMessage(unchecked((uint)message), wParam, lParam) == true)
        {
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void LoadPinnedApps(IReadOnlyList<string>? preferredOrder = null)
    {
        var result = WindowsTaskbarPinImporter.Import();
        var apps = result.Apps.ToList();
        apps.AddRange(LoadCustomShortcuts(apps));
        foreach (var app in apps)
        {
            app.Icon = DockIcon(app.ExecutablePath, app.IsCustomShortcut);
        }

        if (preferredOrder is { Count: > 0 })
        {
            var orderMap = preferredOrder
                .Select((path, index) => (path, index))
                .ToDictionary(pair => pair.path, pair => pair.index, StringComparer.OrdinalIgnoreCase);

            apps.Sort((a, b) =>
            {
                var hasA = orderMap.TryGetValue(a.ExecutablePath, out var indexA);
                var hasB = orderMap.TryGetValue(b.ExecutablePath, out var indexB);
                if (hasA && hasB) return indexA.CompareTo(indexB);
                if (hasA) return -1;
                if (hasB) return 1;
                return 0;
            });
        }

        foreach (var app in apps)
        {
            _pinnedApps.Add(app);
        }

        if (result.Error is not null)
        {
            ShowStatus(result.Error);
        }
    }

    /// <summary>A per-app rule says the dock steps aside while that app is in front: set it for the window now in front.</summary>
    private void UpdateStepAside(nint foreground)
    {
        if (_autoHideController is null || _windowTracker is null) return;
        var window = _windowTracker.Snapshot.FirstOrDefault(candidate => candidate.Handle == foreground);
        _autoHideController.StepAside = AppRules.HidesDockInFront(((App)Application.Current).Prefs.WindowRules, window);
    }

    /// <summary>A rule was changed from a menu: the running apps and the step-aside state follow at once.</summary>
    private void AppRulesChanged()
    {
        ApplyAutoHideHitArea();
        if (_windowTracker is null) return;
        UpdateRunningApps(_windowTracker.Snapshot);
        UpdateStepAside(_foregroundWindow);
    }

    private void WindowTracker_WindowsChanged(object? sender, IReadOnlyList<TrackedWindow> windows)
    {
        ScheduleDesktopCheck();
        RetryStandInIcons();
        windows = DockWindows(windows);
        foreach (var path in _lastSelectedWindows.Keys.Where(path => !windows.Any(window =>
                     window.MatchesTarget(path))).ToList())
        {
            _lastSelectedWindows.Remove(path);
        }
        UpdateNotificationBadges(_pinnedApps, windows);
        UpdateWindowIndicators(windows);
        if (UpdateRunningApps(windows, includesDesktopFilter: true))
        {
            ResizeDockToContent();
            _replacementSession?.RefreshPosition();
        }

        if (_thumbnailPreview.IsVisible)
        {
            var activeHandles = _thumbnailPreview.ActiveHandles;
            if (activeHandles.Count > 0 && !activeHandles.Any(h => windows.Any(w => w.Handle == h)))
            {
                _thumbnailPreview.Hide();
            }
        }
    }

    private void UpdateNotificationBadges(
        ObservableCollection<DockApp> apps,
        IReadOnlyList<TrackedWindow> windows)
    {
        for (var index = 0; index < apps.Count; index++)
        {
            var app = apps[index];
            var enabled = _preferences.Current.NotificationBadgesEnabled;
            var hasNotification = enabled && windows.Any(window => window.HasNotification
                && TaskbarFlashWatcher.Owns(app.ExecutablePath, window, _preferences.Current.AppGroups));
            if (app.HasNotification != hasNotification)
            {
                app.HasNotification = hasNotification;
            }
            // The number comes from the Windows notification list, matched to the app by its Windows app id or its program.
            var count = enabled && Dockhaven.Services.Notifications.NotificationFeed.Shared.Items.Count > 0
                ? Dockhaven.Services.Notifications.NotificationFeed.CountFor(Dockhaven.Services.Notifications.NotificationFeed.Shared.Items, AppIds(app, windows), app.ExecutablePath)
                : 0;
            if (app.NotificationCount != count) app.NotificationCount = count;
        }
    }

    private static IEnumerable<string?> AppIds(DockApp app, IReadOnlyList<TrackedWindow> windows)
    {
        if (InstalledApp.IsShellTarget(app.ExecutablePath)) yield return app.ExecutablePath[InstalledApp.ShellPrefix.Length..];
        foreach (var window in windows.Where(window => window.MatchesTarget(app.ExecutablePath)))
        {
            yield return window.AppId;
            yield return Dockhaven.Services.NativeJumpListSession.AppIdForWindow(window.Handle);
        }
    }

    private bool UpdateRunningApps(IReadOnlyList<TrackedWindow> windows, bool includesDesktopFilter = false)
    {
        using var busy = UiWatchdog.Doing(UiWork.DockItems);
        if (!includesDesktopFilter) windows = DockWindows(windows);
        var pinnedPaths = _pinnedApps.Select(app => app.ExecutablePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var windowRules = ((App)Application.Current).Prefs.WindowRules;
        var unpinned = windows
            .Where(window => window.ExecutablePath is not null
                && File.Exists(window.ExecutablePath)
                && !AppRules.HiddenFromDock(windowRules, window)
                && !pinnedPaths.Contains(window.DockTarget!)
                && (window.AppId is null || !pinnedPaths.Contains(InstalledApp.ShellPrefix + window.AppId)))
            .ToArray();
        var desiredPaths = unpinned
            .Select(window => window.DockTarget!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var executablePath in desiredPaths)
        {
            CancelRunningAppExit(executablePath);
        }

        var currentApps = _runningApps.ToDictionary(app => app.ExecutablePath, StringComparer.OrdinalIgnoreCase);
        var desiredApps = unpinned
            .GroupBy(window => window.DockTarget!, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var executablePath = group.Key;
                var hasNotification = _preferences.Current.NotificationBadgesEnabled && group.Any(window => window.HasNotification);
                if (currentApps.TryGetValue(executablePath, out var existingApp))
                {
                    existingApp.HasNotification = hasNotification;
                    UpdateNotificationBadges([existingApp], windows);
                    existingApp.IsForeground = group.Any(window => window.Handle == _foregroundWindow);
                    existingApp.WindowCount = group.Count();
                    return existingApp;
                }

                var first = group.First();
                var name = first.IsBrowserApp
                    ? Services.Notifications.NotificationApps.Name(first.AppId!)
                    : GetApplicationName(executablePath);
                return new DockApp(name, executablePath)
                {
                    Icon = DockIcon(executablePath),
                    HasNotification = hasNotification,
                    IsForeground = group.Any(window => window.Handle == _foregroundWindow),
                    WindowCount = group.Count()
                };
            })
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(app => app.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var layoutChanged = !_runningApps.Select(app => app.ExecutablePath)
            .SequenceEqual(desiredApps.Select(app => app.ExecutablePath), StringComparer.OrdinalIgnoreCase);

        for (var desiredIndex = 0; desiredIndex < desiredApps.Count; desiredIndex++)
        {
            var desiredApp = desiredApps[desiredIndex];
            if (desiredIndex < _runningApps.Count
                && string.Equals(_runningApps[desiredIndex].ExecutablePath, desiredApp.ExecutablePath, StringComparison.OrdinalIgnoreCase))
            {
                if (_runningApps[desiredIndex] != desiredApp)
                {
                    _runningApps[desiredIndex] = desiredApp;
                }

                continue;
            }

            var existingIndex = -1;
            for (var index = desiredIndex + 1; index < _runningApps.Count; index++)
            {
                if (string.Equals(_runningApps[index].ExecutablePath, desiredApp.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                {
                    existingIndex = index;
                    break;
                }
            }

            if (existingIndex >= 0)
            {
                _runningApps.Move(existingIndex, desiredIndex);
                if (_runningApps[desiredIndex] != desiredApp)
                {
                    _runningApps[desiredIndex] = desiredApp;
                }
            }
            else
            {
                _runningApps.Insert(desiredIndex, desiredApp);
            }
        }

        for (var index = _runningApps.Count - 1; index >= desiredApps.Count; index--)
        {
            var closing = _runningApps[index];
            closing.WindowCount = 0;
            closing.IsForeground = false;
            AnimateRunningAppRemoval(closing);
        }

        UpdateRunningAppsDivider();
        UpdateRecentApps(desiredPaths);
        ApplyRunningMarks();
        return layoutChanged;
    }

    /// <summary>The optional recent-apps part: remembers programs seen running and offers the ones that are closed now.</summary>
    private void UpdateRecentApps(IReadOnlySet<string> runningPaths)
    {
        var prefs = ((App)Application.Current).Prefs;
        if (!prefs.RecentAppsSection)
        {
            if (_recentApps.Count > 0) _recentApps.Clear();
            RecentAppsSection.Visibility = Visibility.Collapsed;
            return;
        }
        var stored = RecentApps.Seen(prefs.RecentApps, runningPaths.Where(p => !p.StartsWith(InstalledApp.ShellPrefix, StringComparison.Ordinal) && ShortcutPolicy.Allowed(p)));
        if (!stored.SequenceEqual(prefs.RecentApps, StringComparer.Ordinal))
        {
            prefs.RecentApps = stored;
            try { prefs.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var pinned = _pinnedApps.Select(a => a.ExecutablePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visible = RecentApps.Visible(stored, new HashSet<string>(runningPaths, StringComparer.OrdinalIgnoreCase), pinned, File.Exists);
        if (!visible.SequenceEqual(_recentApps.Select(a => a.ExecutablePath), StringComparer.OrdinalIgnoreCase))
        {
            _recentApps.Clear();
            foreach (var path in visible)
                _recentApps.Add(new DockApp(GetApplicationName(path), path) { Icon = DockIcon(path, false), Indicator = prefs.RunningIndicator });
        }
        RecentAppsSection.Visibility = _recentApps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Takes one program off the recent-apps list (it comes back only if it runs again).</summary>
    private void ForgetRecentApp(string path)
    {
        var prefs = ((App)Application.Current).Prefs;
        prefs.RecentApps = prefs.RecentApps.Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)).ToList();
        try { prefs.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        _recentApps.Clear();
        if (_windowTracker is not null) UpdateRunningApps(_windowTracker.Snapshot);
    }

    private void UpdateRunningAppsDivider() =>
        RunningAppsDivider.Visibility = _runningApps.Count > 0 && !_widgetBar.IsEditing ? Visibility.Visible : Visibility.Collapsed;

    private void PlaceRunningAppsSection()
    {
        var children = DockContents.Children;
        var current = children.IndexOf(RunningAppsSection);
        var target = _preferences.Current.RunningAppsPlacement switch
        {
            RunningAppsPlacement.BeforePins => children.IndexOf(PinnedApps),
            RunningAppsPlacement.AfterTools => children.IndexOf(StatusText) + 1,
            RunningAppsPlacement.End => children.Count,
            _ => children.IndexOf(PinnedApps) + 1
        };
        if (target > current) target--;
        if (target == current) return;
        children.RemoveAt(current);
        children.Insert(target, RunningAppsSection);
    }

    private void CancelRunningAppExit(string executablePath)
    {
        if (!_exitingRunningPaths.Remove(executablePath))
        {
            return;
        }

        var app = _runningApps.FirstOrDefault(candidate =>
            string.Equals(candidate.ExecutablePath, executablePath, StringComparison.OrdinalIgnoreCase));
        var button = app is null ? null : FindVisualChild<Button>(RunningApps.ItemContainerGenerator.ContainerFromItem(app));
        if (button is null) return;

        button.BeginAnimation(UIElement.OpacityProperty, null);
        button.Opacity = 1;
        button.IsHitTestVisible = true;
        if (button.RenderTransform is ScaleTransform scale)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = 1;
            scale.ScaleY = 1;
        }
    }

    private void AnimateRunningAppRemoval(DockApp app)
    {
        if (!_exitingRunningPaths.Add(app.ExecutablePath))
        {
            return;
        }

        AnimateDockAppRemoval(RunningApps, _runningApps, app, () =>
        {
            _exitingRunningPaths.Remove(app.ExecutablePath);
            ResizeDockToContent();
            _replacementSession?.RefreshPosition();
        });
    }

    private void AnimateDockAppRemoval(
        ItemsControl owner,
        ObservableCollection<DockApp> apps,
        DockApp app,
        Action afterRemoval)
    {
        var button = FindVisualChild<Button>(owner.ItemContainerGenerator.ContainerFromItem(app));
        if (!_preferences.Current.Animate || !SystemParameters.ClientAreaAnimation || button?.RenderTransform is not ScaleTransform scale)
        {
            RemoveDockApp(apps, app);
            afterRemoval();
            return;
        }

        button.IsHitTestVisible = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(135))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fade.Completed += (_, _) =>
        {
            if (ReferenceEquals(owner, RunningApps) && !_exitingRunningPaths.Contains(app.ExecutablePath))
            {
                return;
            }
            RemoveDockApp(apps, app);
            afterRemoval();
        };
        button.BeginAnimation(UIElement.OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, TimeSpan.FromMilliseconds(135))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, TimeSpan.FromMilliseconds(135))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private static void RemoveDockApp(ObservableCollection<DockApp> apps, DockApp app)
    {
        var index = apps.IndexOf(app);
        if (index >= 0)
        {
            apps.RemoveAt(index);
        }
    }

    private static T? FindVisualChild<T>(DependencyObject? parent) where T : DependencyObject
    {
        if (parent is null)
        {
            return null;
        }

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                return match;
            }

            var descendant = FindVisualChild<T>(child);
            if (descendant is not null)
            {
                return descendant;
            }
        }

        return null;
    }

    private void DockAppButton_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button tile)
        {
            if (GetButtonIcon(tile) is { } face) OrientIcon(face);
            PointTooltip(tile);
        }
        if (!_preferences.Current.Animate || !SystemParameters.ClientAreaAnimation || sender is not Button button)
        {
            return;
        }

        var scale = new ScaleTransform();
        button.RenderTransform = scale;
        // Keep the new application visible on its first rendered frame.
        button.Opacity = 1;
        scale.ScaleX = 0.95;
        scale.ScaleY = 0.95;
        var duration = TimeSpan.FromMilliseconds(165);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.95, 1, duration) { EasingFunction = easing });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.95, 1, duration) { EasingFunction = easing });
    }

    private void DockApp_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Snapshot before Button focus handling and preview dismissal can change foreground activation.
        var foreground = NativeWindowTracker.GetForegroundApplicationWindow();
        _foregroundAtAppPress = foreground != 0 ? foreground : _foregroundWindow;

        if (sender is Button { DataContext: DockApp app } && _pinnedApps.Contains(app))
        {
            _dragStartPoint = e.GetPosition(this);
            _draggedApp = app;
        }
        else
        {
            _draggedApp = null;
        }
    }

    /// <summary>Runs the user's action for a middle-click or a click with Shift, Ctrl or Alt; false means "do the normal click".</summary>
    private bool RunClickAction(DockApp app, System.Windows.Input.MouseButton button)
    {
        if (app.IsLayoutItem) return true;
        var action = DockClickActions.Resolve(((App)System.Windows.Application.Current).Prefs, button, System.Windows.Input.Keyboard.Modifiers);
        return action != ClickAction.Normal && DockClickActions.Run((App)System.Windows.Application.Current, action, app.ExecutablePath, app.LaunchArguments,
            () => (_windowTracker?.Snapshot.Where(w => w.MatchesTarget(app.ExecutablePath)).Select(w => w.Handle).ToList() ?? []), ShowStatus);
    }

    /// <summary>Gives the dock icons the chosen running-mark style (called when icons are added and when the option changes).</summary>
    internal void ApplyRunningMarks()
    {
        var indicator = DockLayoutKit.Safe(((App)Application.Current).Prefs.RunningIndicator);
        foreach (var app in _pinnedApps.Concat(_runningApps))
        {
            app.Indicator = indicator;
        }
    }

    private void DockApp_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton != System.Windows.Input.MouseButton.Middle || sender is not Button { DataContext: DockApp app }) return;
        if (RunClickAction(app, System.Windows.Input.MouseButton.Middle)) e.Handled = true;
    }

    private void DockApp_PreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _draggedApp = null;
    }

    private void DockApp_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || _draggedApp is null || sender is not Button button)
        {
            return;
        }

        var currentPoint = e.GetPosition(this);
        var diff = _dragStartPoint - currentPoint;
        if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            var app = _draggedApp;
            _draggedApp = null;
            _foregroundAtAppPress = null;
            _previewCloseTimer.Stop();
            _thumbnailPreview.Hide();
            ResetMagnification();
            DragDrop.DoDragDrop(button, app, DragDropEffects.Move);
        }
    }

    private void DockApp_DragOver(object sender, DragEventArgs e)
    {
        if (_preferences.Current.DropOnDockItems && sender is Button { DataContext: DockApp destination }
            && DockItemDrop.DragOver(e, destination)) return;
        if (e.Data.GetDataPresent(typeof(DockApp))
            && sender is Button targetButton
            && targetButton.DataContext is DockApp targetApp
            && _pinnedApps.Contains(targetApp))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
        else
        {
            if (HasDroppable(e.Data)) return; // files and links: the dock adds them as shortcuts
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }
    }

    private void DockApp_Drop(object sender, DragEventArgs e)
    {
        if (_preferences.Current.DropOnDockItems && sender is Button { DataContext: DockApp destination }
            && DockItemDrop.Drop(e, destination)) return;
        if (!e.Data.GetDataPresent(typeof(DockApp))) return;
        if (e.Data.GetData(typeof(DockApp)) is DockApp sourceApp
            && sender is Button targetButton
            && targetButton.DataContext is DockApp targetApp
            && _pinnedApps.Contains(sourceApp)
            && _pinnedApps.Contains(targetApp)
            && !ReferenceEquals(sourceApp, targetApp))
        {
            var oldIndex = _pinnedApps.IndexOf(sourceApp);
            var newIndex = _pinnedApps.IndexOf(targetApp);
            if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
            {
                _pinnedApps.Move(oldIndex, newIndex);
                SavePinOrder();
                _replacementSession?.RefreshPosition();
            }
        }

        e.Handled = true;
    }

    private void DockApp_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        _foregroundAtAppPress = null;
    }

    private void DockApp_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is Button { DataContext: DockApp app } && _windowTracker is not null)
            e.Handled = WindowPlacement.Cycle(_windowTracker.Snapshot.Where(window =>
                window.MatchesTarget(app.ExecutablePath)), _foregroundWindow, e.Delta);
    }

    private void DockApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: DockApp app })
        {
            return;
        }

        if (RunClickAction(app, System.Windows.Input.MouseButton.Left)) { _foregroundAtAppPress = null; return; }
        var foregroundAtPress = _foregroundAtAppPress;
        _foregroundAtAppPress = null;
        _previewCloseTimer.Stop();
        _thumbnailPreview.Hide();
        // The window is opening or minimizing (possibly with the genie effect); no hover preview on top.
        _suppressPreviewsUntil = DateTime.UtcNow.AddMilliseconds(1200);
        AnimateActivationFeedback((Button)sender);
        OpenDockApp(app, toggleIfForeground: true, foregroundAtPress, (Button)sender);
    }

    internal void OpenKeyboardStart(bool dockhaven = false)
    {
        if (_autoHideController?.IsHidden == true) _autoHideController.AnimateReveal();
        if (dockhaven) OpenStart(dockhaven);
        else StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private void StartButton_Click(object sender, RoutedEventArgs e) => OpenStart(dockhaven: false);

    private void OpenStart(bool dockhaven)
    {
        using var busy = UiWatchdog.Doing(UiWork.StartMenu);
        _previewCloseTimer.Stop();
        _thumbnailPreview.Hide();
        var settings = _preferences.Current;
        if (!App.OpensWindowsStart(settings, dockhaven))
        {
            StartMenuWindow.Toggle(StartButton, (Edge)settings.Edge, settings,
                _pinnedApps.Select(app => new StartMenuWindow.Entry(app.Name, () => OpenDockApp(app),
                    Icon: app.Icon, Target: app.ExecutablePath)),
                (target, name) => AddShortcuts([target], name),
                target => _pinnedApps.Any(app => string.Equals(app.ExecutablePath, target, StringComparison.OrdinalIgnoreCase)));
            return;
        }
        if (CloseStartMenuIfOpen()) return;
        const uint wmSysCommand = 0x0112;
        const int scTaskList = 0xF130;
        if (_source is null || !PostMessage(_source.Handle, wmSysCommand, scTaskList, 0))
        {
            ShowStatus("Windows Başlat menüsüne açılma isteği gönderilemedi.");
        }
    }

    private static (ScaleTransform Scale, TranslateTransform Translate) GetIconTransforms(FrameworkElement icon)
    {
        if (icon.RenderTransform is TransformGroup group)
        {
            // Transforms declared in templates are sealed; swap in an editable copy once.
            if (group.IsFrozen || group.Children.Any(child => child.IsFrozen))
            {
                group = group.Clone();
                icon.RenderTransform = group;
            }

            var s = group.Children.OfType<ScaleTransform>().FirstOrDefault();
            var t = group.Children.OfType<TranslateTransform>().FirstOrDefault();
            if (s is not null && t is not null)
            {
                return (s, t);
            }
        }

        var newScale = new ScaleTransform();
        var newTranslate = new TranslateTransform();
        var newGroup = new TransformGroup();
        newGroup.Children.Add(newScale);
        newGroup.Children.Add(newTranslate);
        icon.RenderTransform = newGroup;
        icon.RenderTransformOrigin = new Point(0.5, 0.95);
        return (newScale, newTranslate);
    }

    private static FrameworkElement? GetButtonIcon(Button button) => button.Content as FrameworkElement;

    private IEnumerable<Button> GetAllDockButtons()
    {
        yield return StartButton;
        yield return AppGridButton;
        yield return DesktopButton;
        yield return FilesDesktopButton;
        yield return NotificationsButton;

        foreach (var items in new[] { PinnedApps, RunningApps, RecentAppsList })
            for (var i = 0; i < items.Items.Count; i++)
                if (FindVisualChild<Button>(items.ItemContainerGenerator.ContainerFromIndex(i)) is { } button)
                    yield return button;

        yield return DownloadsButton;
        yield return TrashButton;
    }

    private void AnimateActivationFeedback(Button button)
    {
        if (!_preferences.Current.Animate || !SystemParameters.ClientAreaAnimation) return;
        var icon = GetButtonIcon(button);
        if (icon is null) return;

        var (_, translate) = GetIconTransforms(icon);
        translate.BeginAnimation(TranslateTransform.YProperty, ClickBounce(12));
    }

    /// <summary>The two hops of a dock icon, <paramref name="height"/> high: after a click, and when its app asks for attention.</summary>
    internal static DoubleAnimationUsingKeyFrames ClickBounce(double height) =>
        new()
        {
            Duration = TimeSpan.FromMilliseconds(420),
            KeyFrames =
            {
                new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                new EasingDoubleKeyFrame(-height, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }),
                new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240)),
                    new CubicEase { EasingMode = EasingMode.EaseIn }),
                new EasingDoubleKeyFrame(-height * 5 / 12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(330)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }),
                new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(420)),
                    new CubicEase { EasingMode = EasingMode.EaseIn })
            }
        };

    /// <summary>
    /// Magnification: tiles near the pointer grow from their bottom edge and push their
    /// neighbours apart (the dock widens), instead of just scaling on top of each other.
    /// Distances are measured in the un-magnified layout so the effect doesn't feed back on itself.
    /// </summary>
    private void DockSurface_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        // While a panel stands on the dock the tiles keep still, so the panel stays joined to its tile.
        if (EdgePanel.StandsOnDock)
        {
            LiftHovered(null);
            return;
        }
        var buttons = GetAllDockButtons().Where(button => button.IsVisible && button.IsHitTestVisible).ToList();
        var hit = buttons.FirstOrDefault(button => button.IsMouseOver);
        if (_rowFit < 1 || (double)FindResource("DockHoverScale") <= 1 || !_preferences.Current.Animate || !SystemParameters.ClientAreaAnimation)
        {
            // Without magnification the tile under the pointer rises a little, so it is clear which one it is.
            LiftHovered(hit);
            return;
        }

        LiftHovered(null);
        if (hit is not null)
            MagnifyAt(e.GetPosition(DockContents).X, buttons, hit);
        else if (_magnifiedButtons.Count > 0)
            ResetMagnification();
    }

    private Button? _liftedButton;

    /// <summary>Raises <paramref name="button"/>'s tile a few pixels (and lowers the one raised before).</summary>
    private void LiftHovered(Button? button)
    {
        if (ReferenceEquals(button, _liftedButton)) return;
        var animate = _preferences.Current.Animate && SystemParameters.ClientAreaAnimation;
        void Move(Button target, double to)
        {
            if (GetButtonIcon(target) is not { } icon) return;
            var (_, translate) = GetIconTransforms(icon);
            if (!animate)
            {
                translate.BeginAnimation(TranslateTransform.YProperty, null);
                translate.Y = to;
                return;
            }
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(110))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
        if (_liftedButton is { } previous) Move(previous, 0);
        _liftedButton = button;
        if (button is not null) Move(button, -7);
    }

    private void MagnifyAt(double mouseX, List<Button> buttons, Button hit)
    {
        var cell = Application.Current.Resources["DockCellSize"] is double size ? size : 50;
        var maxScale = (double)FindResource("DockHoverScale");
        var influenceRadius = cell * 3.2;

        buttons.Sort((a, b) => a.TranslatePoint(new Point(), DockContents).X.CompareTo(b.TranslatePoint(new Point(), DockContents).X));
        var baseLefts = new double[buttons.Count];
        double extra = 0;
        double? baseMouse = null;
        for (var i = 0; i < buttons.Count; i++)
        {
            var width = buttons[i].ActualWidth > 0 ? buttons[i].ActualWidth : cell;
            var left = buttons[i].TranslatePoint(new Point(), DockContents).X;
            baseLefts[i] = left - extra;
            if (ReferenceEquals(buttons[i], hit))
                baseMouse = baseLefts[i] + Math.Clamp((mouseX - left) / width, 0, 1) * cell;
            extra += width - cell;
        }
        if (baseMouse is not { } pointer) return;

        double totalExtra = 0;
        var magnified = new List<Button>();
        for (var i = 0; i < buttons.Count; i++)
        {
            var button = buttons[i];
            var icon = GetButtonIcon(button);
            if (icon is null) continue;
            var distance = Math.Abs(pointer - (baseLefts[i] + cell / 2));
            var targetScale = 1.0;
            if (distance < influenceRadius)
            {
                var factor = Math.Cos(distance / influenceRadius * (Math.PI / 2));
                targetScale = 1.0 + (maxScale - 1.0) * factor * factor;
            }

            var (scale, _) = GetIconTransforms(icon);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = targetScale;
            scale.ScaleY = targetScale;
            button.BeginAnimation(WidthProperty, null);
            if (targetScale > 1.005)
            {
                button.Width = cell * targetScale;
                totalExtra += cell * (targetScale - 1);
                magnified.Add(button);
            }
            else
            {
                button.ClearValue(WidthProperty);
            }
        }

        foreach (var button in _magnifiedButtons.Except(magnified))
        {
            button.BeginAnimation(WidthProperty, null);
            button.ClearValue(WidthProperty);
            if (GetButtonIcon(button) is { } icon)
            {
                var (scale, _) = GetIconTransforms(icon);
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
            }
        }
        _magnifiedButtons.Clear();
        _magnifiedButtons.AddRange(magnified);
        _magnifiedIcons.Clear();
        _magnifiedIcons.AddRange(magnified.Select(GetButtonIcon).OfType<FrameworkElement>());

        if (!double.IsNaN(_baseSurfaceWidth))
        {
            var length = _dockArea.Width > 0 ? _dockArea.Width : Services.DockGeometry.Vertical ? ActualHeight : ActualWidth;
            var maximum = Math.Max(_baseSurfaceWidth, length - DockSurface.Margin.Left - DockSurface.Margin.Right);
            DockSurface.BeginAnimation(WidthProperty, null);
            DockSurface.Width = Math.Min(maximum, _baseSurfaceWidth + totalExtra);
        }
    }

    private void DockSurface_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => _autoHideController?.OnMouseEnterDock();

    private void DockSurface_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        LiftHovered(null);
        ResetMagnification();
        _autoHideController?.OnMouseLeaveDock();
    }

    private void DockEdgeTrigger_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => _autoHideController?.OnMouseEnterEdge();
    private void DockEdgeTrigger_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => _autoHideController?.OnMouseLeaveEdge();

    /// <summary>
    /// Lets the magnified tiles settle back to their size. <paramref name="atRest"/> runs with the layout already
    /// at rest (before the settling starts), to read where a tile will end up.
    /// </summary>
    private void ResetMagnification(Action? atRest = null)
    {
        if (_magnifiedButtons.Count == 0 && _magnifiedIcons.Count == 0)
        {
            atRest?.Invoke();
            return;
        }
        var animate = _preferences.Current.Animate && SystemParameters.ClientAreaAnimation;
        var duration = animate ? TimeSpan.FromMilliseconds(160) : TimeSpan.Zero;
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        foreach (var icon in _magnifiedIcons)
        {
            var (scale, _) = GetIconTransforms(icon);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, duration) { EasingFunction = easing });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, duration) { EasingFunction = easing });
        }

        // Widths fall back to the cell size: clear the local value, then animate from where they were.
        var widths = _magnifiedButtons.Select(button => (Button: button, From: button.ActualWidth)).ToList();
        foreach (var (button, _) in widths)
        {
            button.BeginAnimation(WidthProperty, null);
            button.ClearValue(WidthProperty);
        }
        var surfaceFrom = DockSurface.ActualWidth;
        if (!double.IsNaN(_baseSurfaceWidth))
        {
            DockSurface.BeginAnimation(WidthProperty, null);
            DockSurface.Width = _baseSurfaceWidth;
        }
        if (atRest is not null)
        {
            UpdateLayout();
            atRest();
        }
        if (animate)
        {
            foreach (var (button, from) in widths)
                button.BeginAnimation(WidthProperty, new DoubleAnimation(from, button.Width, duration) { EasingFunction = easing, FillBehavior = FillBehavior.Stop });
            if (!double.IsNaN(_baseSurfaceWidth))
                DockSurface.BeginAnimation(WidthProperty, new DoubleAnimation(surfaceFrom, _baseSurfaceWidth, duration) { EasingFunction = easing, FillBehavior = FillBehavior.Stop });
        }

        _magnifiedButtons.Clear();
        _magnifiedIcons.Clear();
    }

    private void OpenDockApp(DockApp app, bool toggleIfForeground = false, nint? foregroundAtPress = null, FrameworkElement? anchor = null)
    {
        using var busy = UiWatchdog.Doing(UiWork.Launch);
        if (TryOpenShortcut(app, anchor)) return;
        var executablePath = app.ExecutablePath;
        var existingWindow = foregroundAtPress is { } pressedWindow
            ? _windowTracker?.Snapshot.FirstOrDefault(window => window.Handle == pressedWindow
                && window.MatchesTarget(executablePath))
            : null;
        existingWindow ??= FindNextWindowForExecutable(executablePath);
        if (!_preferences.Current.CurrentDesktopOnly) existingWindow ??= FindOtherDesktopWindow(executablePath);
        if (existingWindow is not null)
        {
            if (anchor is not null && TryGenie(existingWindow.Handle, existingWindow.DockTarget ?? executablePath,
                    toggleIfForeground, foregroundAtPress, anchor))
            {
                _lastSelectedWindows[executablePath] = existingWindow.Handle;
                ClearStatus();
                return;
            }

            var activated = toggleIfForeground
                ? NativeWindowTracker.ToggleActivation(existingWindow.Handle, existingWindow.DockTarget ?? executablePath, foregroundAtPress)
                : NativeWindowTracker.Activate(existingWindow.Handle);
            if (!activated)
            {
                ShowStatus("Pencereyi öne getirme veya küçültme isteği tamamlanamadı. Windows odağı engellemiş olabilir.");
                return;
            }

            _lastSelectedWindows[executablePath] = existingWindow.Handle;
            ClearStatus();
            return;
        }

        var shellApp = InstalledApp.IsShellTarget(executablePath);
        // Every launch goes through the policy: a pin, a recent app or a restored backup must not start a script or a network program.
        if (!ShortcutPolicy.Allowed(executablePath))
        {
            ShowStatus(UiText.Get("ClickNotAllowed"));
            return;
        }
        if (!shellApp && !File.Exists(executablePath))
        {
            ShowStatus("Uygulama dosyası bulunamadı. Windows görev çubuğundaki kısayolu güncelleyin.");
            return;
        }

        try
        {
            if (shellApp)
            {
                InstalledApp.LaunchShellTarget(executablePath);
                ClearStatus();
                return;
            }
            Process.Start(new ProcessStartInfo(executablePath)
            {
                Arguments = app.LaunchArguments ?? string.Empty,
                UseShellExecute = true
            });
            if (anchor is not null && GenieEnabled)
            {
                _genie.ExpectLaunch(executablePath, GetGenieTarget(anchor));
            }
            ClearStatus();
        }
        catch (Win32Exception)
        {
            ShowStatus("Uygulama Windows tarafından başlatılamadı.");
        }
        catch (InvalidOperationException)
        {
            ShowStatus("Uygulama başlatma isteği tamamlanamadı.");
        }
        catch (UnauthorizedAccessException)
        {
            ShowStatus("Uygulamayı başlatmak için erişim izni yok.");
        }
        catch (IOException)
        {
            ShowStatus("Uygulama dosyasına erişilemedi.");
        }
    }

    // Drawn on the processor (low-memory mode) the genie's window picture stutters, so windows then minimize plainly.
    private bool GenieEnabled => _preferences.Current.Animate && _preferences.Current.GenieEffectEnabled
        && (
            SystemParameters.MinimizeAnimation && Application.Current is not App { SoftwareRendering: true });

    /// <summary>Screen rectangle (physical pixels) of the clicked dock tile, magnification included.</summary>
    private static Rect GetGenieTarget(FrameworkElement anchor)
    {
        var tile = anchor is Button { Content: FrameworkElement content } ? content : anchor;
        var topLeft = tile.PointToScreen(new Point(0, 0));
        var bottomRight = tile.PointToScreen(new Point(tile.ActualWidth, tile.ActualHeight));
        return new Rect(topLeft, bottomRight);
    }

    /// <summary>Minimize into / restore out of the dock tile with the genie effect when possible.</summary>
    private bool TryGenie(nint window, string executablePath, bool toggleIfForeground, nint? foregroundAtPress, FrameworkElement anchor)
    {
        if (!GenieEnabled) return false;
        var target = GetGenieTarget(anchor);
        if (toggleIfForeground)
        {
            var minimizeTarget = NativeWindowTracker.GetMinimizeTarget(window, executablePath, foregroundAtPress);
            if (minimizeTarget != 0) return _genie.TryMinimize(minimizeTarget, target);
        }

        return NativeWindowTracker.IsMinimized(window) && _genie.TryRestore(window, target, NativeWindowTracker.Activate);
    }

    /// <summary>The icons grow under the pointer only when magnification is on, by the chosen amount.</summary>
    private void ApplyMagnifyPreference()
    {
        var current = _preferences.Current;
        Application.Current.Resources["DockHoverScale"] = current.Magnify && !PowerSaver.Active ? Math.Clamp(current.MagnifyScale, 1.1, 2.2) : 1.0;
        var scale = Math.Clamp(current.DockScale, 0.8, 1.6);
        if (Math.Abs(scale - TaskbarReplacementSession.Scale) < 0.001) return;
        TaskbarReplacementSession.Scale = scale;
        ApplyWidgetHostTransform();
        // A bigger dock needs a taller strip of the screen: the session reserves it and lays the dock out again.
        if (_replacementSession is not null) _replacementSession.RefreshPosition();
        else if (_dockArea.Width > 0) ApplyTaskbarLayout(_dockArea);
    }

    private void DockApp_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _previewCloseTimer.Stop();
        _previewOpenTimer.Stop();
        _previewPending = null;
        if (sender is not Button button) return;
        var hasWindows = button.Tag is string path && _windowTracker?.Snapshot.Any(window =>
            window.MatchesTarget(path)) == true;
        if (!_preferences.Current.PreviewsEnabled || _thumbnailPreview.IsVisible || !hasWindows)
        {
            ShowPreviewFor(button);
            return;
        }
        // No preview yet: wait until the pointer rests here (the tooltip waits meanwhile too).
        ToolTipService.SetIsEnabled(button, false);
        _previewPending = button;
        _previewOpenTimer.Start();
    }

    private void ShowPreviewFor(Button sender)
    {
        using var busy = UiWatchdog.Doing(UiWork.WindowPreview);
        if (!_preferences.Current.PreviewsEnabled)
        {
            if (sender is Button button) ToolTipService.SetIsEnabled(button, true);
            _thumbnailPreview.Hide();
            return;
        }
        if (sender is not Button { Tag: string executablePath })
        {
            return;
        }

        if (_genie.IsBusy || DateTime.UtcNow < _suppressPreviewsUntil)
        {
            _thumbnailPreview.Hide();
            return;
        }

        var matchingWindows = _windowTracker?.Snapshot
            .Where(window => window.MatchesTarget(executablePath))
            .ToList() ?? [];

        ToolTipService.SetIsEnabled((Button)sender, matchingWindows.Count == 0);
        if (matchingWindows.Count == 0)
        {
            _thumbnailPreview.Hide();
            return;
        }

        var appIcon = ((Button)sender).DataContext is DockApp app ? app.Icon : null;
        _previewAnchor = (FrameworkElement)sender;
        _thumbnailPreview.ShowForWindows(matchingWindows, (FrameworkElement)sender, appIcon);
    }

    private void DockApp_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (ReferenceEquals(sender, _previewPending))
        {
            _previewOpenTimer.Stop();
            _previewPending = null;
            if (sender is Button left) ToolTipService.SetIsEnabled(left, true);
        }
        _previewCloseTimer.Stop();
        _previewCloseTimer.Start();
    }

    private void PreviewCloseTimer_Tick(object? sender, EventArgs e)
    {
        _previewCloseTimer.Stop();
        _thumbnailPreview.Hide();
        _autoHideController?.EvaluateState();
    }

    private void ThumbnailPreview_PointerEntered(object? sender, EventArgs e)
    {
        _previewCloseTimer.Stop();
    }

    private void ThumbnailPreview_PointerLeft(object? sender, EventArgs e)
    {
        _previewCloseTimer.Stop();
        _previewCloseTimer.Start();
    }

    private void ThumbnailPreview_PreviewClicked(object? sender, EventArgs e)
    {
        var sourceHandle = _thumbnailPreview.SourceHandle;
        _previewCloseTimer.Stop();
        _thumbnailPreview.Hide();
        if (sourceHandle == 0 || !NativeWindowTracker.Activate(sourceHandle))
        {
            ShowStatus("Önizleme penceresi etkinleştirilemedi. Windows odağı engellemiş olabilir.");
            return;
        }

        ClearStatus();
    }

    private FrameworkElement? _previewAnchor;

    /// <summary>Closes a window; with the closing effect on, it shrinks into the tile it belongs to.</summary>
    private bool CloseWithEffect(nint window, FrameworkElement? anchor)
    {
        if (anchor is { IsVisible: true } && _preferences.Current.CloseAnimation && GenieEnabled && !NativeWindowTracker.IsElevated(window)
            && _genie.TryClose(window, GetGenieTarget(anchor))) return true;
        return NativeWindowTracker.RequestClose(window);
    }

    private void ThumbnailPreview_CloseRequested(object? sender, EventArgs e)
    {
        var sourceHandle = _thumbnailPreview.SourceHandle;
        _previewCloseTimer.Stop();
        _thumbnailPreview.Hide();
        if (sourceHandle == 0 || !CloseWithEffect(sourceHandle, _previewAnchor))
        {
            ShowStatus("Önizlenen pencereye kapatma isteği gönderilemedi.");
            return;
        }

        ClearStatus();
    }

    private TrackedWindow? FindWindowForExecutable(string executablePath)
    {
        return _windowTracker?.Snapshot.FirstOrDefault(window => window.Handle == _foregroundWindow
            && window.MatchesTarget(executablePath))
            ?? _windowTracker?.Snapshot.FirstOrDefault(window =>
                window.MatchesTarget(executablePath));
    }

    private TrackedWindow? FindNextWindowForExecutable(string executablePath)
    {
        var matchingWindows = _windowTracker?.Snapshot.Where(window =>
            window.MatchesTarget(executablePath)).ToList();
        if (matchingWindows is not { Count: > 0 })
        {
            return null;
        }

        var foreground = matchingWindows.FirstOrDefault(window => window.Handle == _foregroundWindow);
        if (foreground is not null)
        {
            return foreground;
        }

        matchingWindows.Sort((left, right) => left.Handle.ToInt64().CompareTo(right.Handle.ToInt64()));
        var previousIndex = _lastSelectedWindows.TryGetValue(executablePath, out var previousHandle)
            ? matchingWindows.FindIndex(window => window.Handle == previousHandle)
            : -1;
        return matchingWindows[(previousIndex + 1) % matchingWindows.Count];
    }

    private void UpdateWindowIndicators(IReadOnlyList<TrackedWindow> windows)
    {
        ApplyRunningMarks();
        for (var index = 0; index < _pinnedApps.Count; index++)
        {
            var app = _pinnedApps[index];
            var matching = windows.Where(window => window.MatchesTarget(app.ExecutablePath)).ToList();
            var isForeground = matching.Any(window => window.Handle == _foregroundWindow);
            var count = matching.Count;
            if (app.IsRunning != (count > 0) || app.IsForeground != isForeground || app.WindowCount != count)
            {
                app.IsForeground = isForeground;
                app.WindowCount = count;
            }
        }
    }

    private static string GetApplicationName(string executablePath)
    {
        var description = FileVersionInfo.GetVersionInfo(executablePath).FileDescription;
        return string.IsNullOrWhiteSpace(description)
            ? Path.GetFileNameWithoutExtension(executablePath)
            : description.Trim();
    }

    private void WindowTracker_ForegroundWindowChanged(nint windowHandle)
    {
        _altTab?.UpdateForeground(windowHandle);
        TrackStartMenu(windowHandle);
        ScheduleDesktopCheck();
        // Windows briefly reports "no foreground window" while focus moves; that is not a switch to
        // another app and must not close the dock's menus or popups.
        if (windowHandle == 0) return;
        _replacementSession?.UpdateForeground(windowHandle);
        UpdateFullScreenAwareness(windowHandle);
        _autoHideController?.CheckWindows();
        GetWindowThreadProcessId(windowHandle, out var processId);
        // Our own windows (menus, cards) are not "the app in front": the dock keeps stepping aside for the app behind them.
        if (processId != Environment.ProcessId) UpdateStepAside(windowHandle);
        // Dock buttons, thumbnail hosts, and menus must not replace the last external foreground window.
        if (processId == Environment.ProcessId) return;
        // Explorer may rebuild the desktop view (wallpaper change, Win+D): keep it clean.
        KeepDesktopClean(windowHandle);
        // Window lists are re-reported whenever any app renames or opens a window; only a real switch closes the menu.
        if (_openContextMenu is not null && windowHandle != _foregroundWindow)
        {
            _openContextMenu.IsOpen = false;
        }
        _foregroundWindow = windowHandle;
        UpdateAdaptiveGlass(windowHandle);
        ClearOpenedAppNotifications(windowHandle);
        UpdateWindowIndicators(_windowTracker?.Snapshot ?? []);
        foreach (var app in _runningApps)
        {
            app.IsForeground = _windowTracker?.Snapshot.Any(window => window.Handle == windowHandle
                && string.Equals(window.ExecutablePath, app.ExecutablePath, StringComparison.OrdinalIgnoreCase)) == true;
        }
        if (_replacementSession?.IsActive == true)
        {
            _replacementSession.RefreshPosition();
        }
    }

    private void ShowStatus(string message)
    {
        StatusText.Text = UiText.LocalizeError(message);
        ResizeDockToContent();
        _replacementSession?.RefreshPosition();
    }

    private void ClearStatus()
    {
        StatusText.Text = string.Empty;
        ResizeDockToContent();
        _replacementSession?.RefreshPosition();
    }

    private async void DockContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu contextMenu)
        {
            return;
        }

        _previewCloseTimer.Stop();
        _thumbnailPreview.Hide();
        ResetMagnification();
        if (_openContextMenu is not null && !ReferenceEquals(_openContextMenu, contextMenu))
            _openContextMenu.IsOpen = false;
        _openContextMenu = contextMenu;
        BeginMenuWatch(contextMenu);

        var pinnedApp = (contextMenu.PlacementTarget as FrameworkElement)?.DataContext as DockApp;
        _contextTargetWasForeground = pinnedApp?.IsForeground == true;
        var hasAppTarget = pinnedApp is not null;
        // Shortcuts added from the menu ("Kısayol ekle") live in the settings, not the pin folder: they are kept too.
        var isPinnedTarget = pinnedApp is { ShortcutPath: not null } or { IsCustomShortcut: true };
        var isRunning = pinnedApp?.IsRunning == true;
        SetMenuItemVisibility(contextMenu, "ActivateDockApp", hasAppTarget && pinnedApp?.IsLayoutItem != true);
        SetMenuItemVisibility(contextMenu, "CloseDockApp", isRunning);
        SetMenuItemVisibility(contextMenu, "TerminateDockApp", isRunning);
        SetMenuItemVisibility(contextMenu, "PinDockApp", hasAppTarget && !isPinnedTarget);
        SetMenuItemVisibility(contextMenu, "UnpinDockApp", isPinnedTarget);
        SetSeparatorVisibility(contextMenu, "RunningCommandsDivider", isRunning);

        if (pinnedApp is null)
        {
            FocusContextMenu(contextMenu);
            return;
        }

        SetMenuCommandParameter(contextMenu, pinnedApp.ExecutablePath);
        if (Directory.Exists(pinnedApp.ExecutablePath)) AddFolderStackMenu(contextMenu, pinnedApp.ExecutablePath);
        AddToGroupMenu(contextMenu, pinnedApp);
        MediaActionsMenu(contextMenu, pinnedApp.ExecutablePath, isPinnedTarget, MediaActionsWindow.Open);
        foreach (var old in contextMenu.Items.OfType<MenuItem>().Where(item => item.Tag as string == "RecentForgetItem").ToList()) contextMenu.Items.Remove(old);
        if (_recentApps.Any(a => string.Equals(a.ExecutablePath, pinnedApp.ExecutablePath, StringComparison.OrdinalIgnoreCase)))
        {
            var forget = new MenuItem { Tag = "RecentForgetItem", Header = UiText.Get("RecentAppsForget") };
            forget.Click += (_, _) => ForgetRecentApp(pinnedApp.ExecutablePath);
            contextMenu.Items.Add(forget);
        }
        var targetWindow = FindWindowForExecutable(pinnedApp.ExecutablePath);
        if (targetWindow is not null)
        {
            ((App)Application.Current).Placement.AddRuleMenu(contextMenu, pinnedApp.ExecutablePath, targetWindow.Handle);
            AlwaysOnTop.AddMenu(contextMenu, targetWindow.Handle, message => ShowStatus(message));
        }
        else { WindowPlacement.RemoveRuleMenu(contextMenu); AlwaysOnTop.RemoveMenu(contextMenu); }
        ((App)Application.Current).AddPipMenu(contextMenu, targetWindow?.Handle ?? 0);
        if (FindMenuItem(contextMenu, "ActivateDockApp") is { } activateMenuItem)
        {
            activateMenuItem.CommandParameter = pinnedApp;
            activateMenuItem.Header = isRunning
                ? (pinnedApp.IsForeground ? UiText.Get("MinimizeWindow") : UiText.Get("ActivateWindow"))
                : pinnedApp.IsCustomShortcut && !pinnedApp.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? UiText.Get("OpenItem") // a file, folder or web link
                    : UiText.Get("OpenApplication");
        }
        if (FindMenuItem(contextMenu, "PinDockApp") is { } pinMenuItem)
        {
            pinMenuItem.CommandParameter = pinnedApp;
        }
        if (FindMenuItem(contextMenu, "UnpinDockApp") is { } unpinMenuItem)
        {
            unpinMenuItem.CommandParameter = pinnedApp;
        }
        FocusContextMenu(contextMenu);
        await LoadJumpListAsync(contextMenu, targetWindow?.Handle ?? 0, pinnedApp.ShortcutPath);
    }

    private async Task LoadJumpListAsync(ContextMenu menu, nint window, string? shortcut)
    {
        var boundary = menu.Items.OfType<Separator>().FirstOrDefault(item => item.Tag as string == "JumpListCommands");
        if (boundary is null) return;
        _jumpListLoad?.Cancel();
        _jumpListLoad?.Dispose();
        var load = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        _jumpListLoad = load;
        ReplaceJumpListItems(menu, boundary, [new MenuItem { Header = UiText.Get("TasksLoading"), IsEnabled = false }]);
        try
        {
            var result = await _jumpLists.ReadAsync(window, shortcut, load.Token);
            if (!menu.IsOpen || !ReferenceEquals(_jumpListLoad, load))
            {
                await _jumpLists.ReleaseAsync(result.SessionId);
                return;
            }
            _jumpListSession = result.SessionId;
            var items = new List<Control>();
            foreach (var group in result.Groups)
            {
                if (items.Count > 0) items.Add(new Separator());
                var heading = new MenuItem { Header = group.Title.Replace("_", "__") };
                heading.SetResourceReference(StyleProperty, "MenuSectionHeading");
                items.Add(heading);
                foreach (var entry in group.Entries)
                {
                    if (entry.IsSeparator) { items.Add(new Separator()); continue; }
                    // Keep the session alive until Click queues invocation; WPF normally closes first.
                    var item = new MenuItem { Header = entry.Title.Replace("_", "__"), StaysOpenOnClick = true };
                    if (entry.Icon is not null) item.Icon = new Image { Source = entry.Icon, Width = 16, Height = 16 };
                    item.Click += async (_, args) =>
                    {
                        args.Handled = true;
                        var invocation = _jumpLists.InvokeAsync(result.SessionId, entry.CommandId, _source?.Handle ?? 0);
                        menu.IsOpen = false;
                        if (!await invocation && IsLoaded)
                            ShowStatus("Uygulama görevi çalıştırılamadı. Menüyü yeniden açıp deneyin.");
                    };
                    items.Add(item);
                }
            }
            if (result.Status != JumpListStatus.Ready)
            {
                var message = result.Status switch
                {
                    JumpListStatus.Empty => UiText.Get("TasksEmpty"),
                    JumpListStatus.IdentityUnavailable => UiText.Get("TasksIdentityUnavailable"),
                    JumpListStatus.Unsupported => UiText.Get("TasksUnsupported"),
                    _ => UiText.Get("TasksReadError")
                };
                items.Add(new MenuItem { Header = message, IsEnabled = false });
            }
            ReplaceJumpListItems(menu, boundary, items);
        }
        catch (OperationCanceledException)
        {
            if (menu.IsOpen && ReferenceEquals(_jumpListLoad, load))
            {
                ReplaceJumpListItems(menu, boundary, [new MenuItem { Header = UiText.Get("TasksTimeout"), IsEnabled = false }]);
            }
        }
        catch (COMException ex)
        {
            Trace.TraceWarning("Shell worker failed: 0x{0:X8}", ex.HResult);
            if (menu.IsOpen && ReferenceEquals(_jumpListLoad, load))
            {
                ReplaceJumpListItems(menu, boundary, [new MenuItem { Header = UiText.Get("TasksServiceError"), IsEnabled = false }]);
            }
        }
    }

    private static void ReplaceJumpListItems(ContextMenu menu, Separator boundary, IReadOnlyList<Control> items)
    {
        foreach (var previous in menu.Items.OfType<Control>().Where(item => item.Tag as string == "JumpListEntry").ToArray())
            menu.Items.Remove(previous);
        var index = menu.Items.IndexOf(boundary);
        foreach (var item in items)
        {
            item.Tag = "JumpListEntry";
            menu.Items.Insert(index++, item);
        }
        boundary.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void FocusContextMenu(ContextMenu menu)
    {
        // No SetForegroundWindow here: activating the popup makes Windows move mouse capture, and a
        // WPF menu that loses capture closes itself at once. Outside clicks are handled by WatchMenu.
        menu.Focus();
    }

    private async void DockContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, _openContextMenu)) return;
        _openContextMenu = null;
        _menuWatch.Stop();
        _autoHideController?.EvaluateState();
        _jumpListLoad?.Cancel();
        if (_jumpListSession is { } session)
        {
            _jumpListSession = null;
            await _jumpLists.ReleaseAsync(session);
        }
    }

    private void DockAppContextMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { CommandParameter: DockApp app })
        {
            if (_contextTargetWasForeground && FindWindowForExecutable(app.ExecutablePath) is { } window)
                NativeWindowTracker.Activate(window.Handle);
            OpenDockApp(app, toggleIfForeground: _contextTargetWasForeground);
        }
    }

    private void PinDockApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { CommandParameter: DockApp app })
        {
            return;
        }

        var (shortcutPath, error) = WindowsTaskbarPinImporter.AddPin(app.Name, app.ExecutablePath, app.LaunchArguments);
        if (error is not null || shortcutPath is null)
        {
            ShowStatus(error ?? "Uygulama sabitlenemedi.");
            return;
        }

        ClearStatus();

        var pinnedApp = new DockApp(app.Name, app.ExecutablePath)
        {
            Icon = app.Icon,
            LaunchArguments = app.LaunchArguments,
            ShortcutPath = shortcutPath,
            HasNotification = app.HasNotification,
            IsForeground = app.IsForeground,
            WindowCount = app.WindowCount
        };

        _runningApps.Remove(app);
        _pinnedApps.Add(pinnedApp);

        SavePinOrder();
        ResizeDockToContent();
        _replacementSession?.RefreshPosition();
    }

    private void SavePinOrder()
    {
        var order = _pinnedApps.Select(app => app.ExecutablePath).ToList();
        var error = _preferences.Save(_preferences.Current with { PinOrder = order });
        if (error is not null) ShowStatus(error);
    }

    private void UnpinDockApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { CommandParameter: DockApp { IsCustomShortcut: true } shortcut })
        {
            RemoveShortcut(shortcut);
            return;
        }
        if (sender is not MenuItem { CommandParameter: DockApp { ShortcutPath: not null } app })
        {
            return;
        }

        var error = WindowsTaskbarPinImporter.RemovePin(app.ShortcutPath);
        if (error is not null)
        {
            ShowStatus(error);
            return;
        }

        ClearStatus();
        AnimateDockAppRemoval(PinnedApps, _pinnedApps, app, () =>
        {
            SavePinOrder();
            if (_windowTracker is not null)
            {
                UpdateRunningApps(_windowTracker.Snapshot);
            }

            ResizeDockToContent();
            _replacementSession?.RefreshPosition();
        });
    }

    private void CloseDockApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { CommandParameter: string executablePath })
        {
            return;
        }

        var (processes, inaccessibleCount) = FindProcessesForExecutable(executablePath);
        var closedCount = 0;
        var failedCount = inaccessibleCount;
        foreach (var process in processes)
        {
            try
            {
                if (process.CloseMainWindow())
                {
                    closedCount++;
                }
                else
                {
                    failedCount++;
                }
            }
            catch (InvalidOperationException)
            {
                // The process exited while the menu command was running.
            }
            catch (Win32Exception)
            {
                failedCount++;
            }
            finally
            {
                process.Dispose();
            }
        }

        if (closedCount > 0 && failedCount == 0)
        {
            ClearStatus();
        }
        else if (closedCount == 0)
        {
            ShowStatus("Uygulamaya normal kapanma isteği gönderilemedi. Zorla kapatmak için süreç sonlandırma seçeneğini kullanın.");
        }
        else
        {
            ShowStatus("Bazı uygulama süreçlerine normal kapanma isteği gönderilemedi.");
        }
    }

    private void TerminateDockApp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { CommandParameter: string executablePath }) return;
        var appName = _pinnedApps.FirstOrDefault(app =>
            string.Equals(app.ExecutablePath, executablePath, StringComparison.OrdinalIgnoreCase))?.Name
            ?? Path.GetFileNameWithoutExtension(executablePath);
        var result = ProcessTermination.Run(executablePath, appName);
        if (ProcessTermination.MessageKey(result) is { } key) ShowStatus(UiText.Get(key));
        else if (result == ProcessTermination.Result.Ended) ClearStatus();
    }

    // Widgets live in the top bar now; it sizes itself, the dock only learns whether it has any.
    private void WidgetBar_LayoutInvalidated(object? sender, EventArgs e)
    {
        UpdateTopBarContent();
        if (!WidgetsInDock) return;
        ResizeDockToContent();
        _replacementSession?.RefreshPosition();
    }

    private void WidgetBar_SettingsRequested(object? sender, EventArgs e)
    {
        OpenSettings_Click(this, new RoutedEventArgs());
        _settingsWindow?.SelectWidgetsTab();
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => OpenFeatureSettings();

    internal void OpenFeatureSettings(string? feature = null)
    {
        using var busy = UiWatchdog.Doing(UiWork.Settings);
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_preferences) { DockApps = EditableDockApps };
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
        if (feature is not null) _settingsWindow.SelectFeature(feature);
    }

    private void PowerSaver_Changed() => Dispatcher.BeginInvoke(() =>
    {
        if (_source is not null) Preferences_Changed(this, EventArgs.Empty);
    });

    private void Preferences_Changed(object? sender, EventArgs e)
    {
        using var busy = UiWatchdog.Doing(UiWork.Options);
        Lyrics.Enabled = LyricsConsent.Allowed(_preferences.Current);
        PowerSaver.Configure(_preferences.Current.BatterySaver, _preferences.Current.BatterySaverAuto);
        DesktopWallpaper.Apply(_preferences.Current);
        ApplyDockEffects();
        UpdateCaptionMinimizeHook();
        _volumeKeys?.Listen(WantsVolumeKeys);
        RefreshCustomIcons();
        RefreshWorkspaceItems();
        _dockPosition = _preferences.Current.Position;
        _thumbnailPreview.AnimationsEnabled = _preferences.Current.Animate;
        ApplyMagnifyPreference();
        _autoHideController?.SetMode(_preferences.Current.AutoHide);
        UpdateStandby();
        ShowShortcutTips();
        ApplyAutoHideHitArea();
        _replacementSession?.UpdateAutoHide(_preferences.Current.AutoHide != AutoHideMode.Disabled);
        _thumbnailPreview.Hide();
        if (_openContextMenu is not null) _openContextMenu.IsOpen = false;
        ResetMagnification();
        _widgetBar.Apply(_preferences.Current.WidgetOptions);
        ApplyDockBell();
        ApplyIsland();
        ApplyAltTab();
        ApplyNumberKeys();
        ApplyWidgetPlacement();
        PlaceRunningAppsSection();
        ApplyDockEdge();
        _topBar?.SetPeekEnabled(_preferences.Current.TopBarPeek);
        ApplyDockGlass();
        _deskWidgets?.SettingsChanged();
        ApplyToastHiding();
        ApplyDesktopIcons(_preferences.Current.HideDesktopIcons);
        if (_windowTracker is not null)
        {
            _windowTracker.TrackOtherDesktops(!_preferences.Current.CurrentDesktopOnly);
            if (_currentDesktopOnly != _preferences.Current.CurrentDesktopOnly)
            {
                _currentDesktopOnly = _preferences.Current.CurrentDesktopOnly;
                UpdateWindowIndicators(DockWindows(_windowTracker.Snapshot));
                UpdateRunningApps(_windowTracker.Snapshot);
            }
            UpdateNotificationBadges(_pinnedApps, _windowTracker.Snapshot);
            UpdateNotificationBadges(_runningApps, _windowTracker.Snapshot);
        }
        if (_replacementSession?.IsActive == true)
        {
            ApplyDockAlignment();
        }
        else
        {
            PositionDock();
        }

    }

    private static MenuItem? FindMenuItem(ItemsControl owner, string tag)
    {
        foreach (var item in owner.Items.OfType<MenuItem>())
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                return item;
            }

            var nested = FindMenuItem(item, tag);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static void SetMenuItemVisibility(ItemsControl owner, string tag, bool visible)
    {
        var item = FindMenuItem(owner, tag);
        if (item is not null)
        {
            item.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static void SetSeparatorVisibility(ItemsControl owner, string tag, bool visible)
    {
        var separator = owner.Items.OfType<Separator>()
            .FirstOrDefault(item => string.Equals(item.Tag as string, tag, StringComparison.Ordinal));
        if (separator is not null)
        {
            separator.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static void SetMenuCommandParameter(ItemsControl owner, string executablePath)
    {
        foreach (var item in owner.Items.OfType<MenuItem>())
        {
            item.CommandParameter = executablePath;
            SetMenuCommandParameter(item, executablePath);
        }
    }

    private static (List<Process> Processes, int InaccessibleCount) FindProcessesForExecutable(string executablePath) =>
        ProcessTermination.Find(executablePath);

    private static void DisposeProcesses(IEnumerable<Process> processes)
    {
        foreach (var process in processes)
        {
            process.Dispose();
        }
    }

    /// <summary>
    /// The transparent area around the dock passes clicks through. Auto-hide adds a thin edge trigger.
    /// </summary>
    private void ApplyAutoHideHitArea()
    {
        var autoHide = _preferences.Current.AutoHide != AutoHideMode.Disabled;
        DockEdgeTrigger.Visibility = autoHide ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyDockAlignment()
    {
        var alignment = _dockPosition switch
        {
            DockPosition.Left => HorizontalAlignment.Left,
            DockPosition.Center => HorizontalAlignment.Center,
            DockPosition.Right => HorizontalAlignment.Right,
            _ => throw new InvalidOperationException("Dock konumu desteklenmiyor.")
        };

        DockSurface.HorizontalAlignment = alignment;
        _replacementSession?.RefreshPosition();
    }

    private void ApplyTaskbarLayout(Size area)
    {
        _dockArea = area;
        // The dock fills the strip reserved for it (64 DIP when replacing the taskbar) and never more,
        // otherwise the bottom of the window clips it.
        var stripHeight = Math.Max(36, area.Height);
        const double bottomGap = 2;
        var scale = TaskbarReplacementSession.Scale;
        var barHeight = Math.Min(Math.Round(62 * scale), stripHeight - bottomGap);
        DockSurface.Margin = new Thickness(12, 0, 12, bottomGap);
        var verticalChrome = DockSurface.Padding.Top + DockSurface.Padding.Bottom
            + DockSurface.BorderThickness.Top + DockSurface.BorderThickness.Bottom;
        var cellHeight = Math.Max(26, barHeight - verticalChrome);
        _dockFullCell = cellHeight;
        _dockChrome = verticalChrome;
        DockSurface.Height = cellHeight + verticalChrome;
        Application.Current.Resources["DockCellHeight"] = cellHeight;
        // Tile on top, a small strip under it for the running dot.
        // The same tile size as before; the 13 DIP left over is split above and below it (the dot sits below).
        _tileSizeForHeight = Math.Clamp(cellHeight - Math.Round(13 * scale), 22, Math.Round(50 * scale));
        ResizeDockToContent();
    }

    private void ApplyTileSize(double tile)
    {
        Application.Current.Resources["DockTileSize"] = tile;
        Application.Current.Resources["DockIconSize"] = Math.Round(tile * 0.76);
        Application.Current.Resources["DockTileRadius"] = new CornerRadius(Math.Round(tile * 0.26));
        Application.Current.Resources["DockGlassRadius"] = new CornerRadius(Math.Round(tile * 0.26) + 6);
        _iconSizeForHeight = Math.Round(tile * 0.76);
        AlignDockWidgets();
        if (_appliedEdge is { } edge && edge != Models.DockEdge.Bottom) OrientAllIcons();
    }

    private void OnFullScreenChanged(bool suppressed)
    {
        _topBar?.SetSuppressed(suppressed);
        _island?.SetSuppressed(suppressed);
        if (!suppressed) return;
        _widgetBar.ClosePopups();
        _previewCloseTimer.Stop();
        _thumbnailPreview.Hide();
        if (_openContextMenu is not null) _openContextMenu.IsOpen = false;
        ResetMagnification();
    }

    private static readonly Services.FitNotes LayoutLines = new();
    private double _dockFullCell, _dockChrome;

    /// <summary>
    /// When the row is too wide and the icons shrink, the dock gets lower with them (from the top), so no empty band
    /// stands above the icons.
    /// </summary>
    private void FitDockHeight()
    {
        if (_dockFullCell <= 0 || Application.Current.Resources["DockTileSize"] is not double tile) return;
        var cell = Math.Min(_dockFullCell, tile + Math.Round(13 * TaskbarReplacementSession.Scale));
        if (Application.Current.Resources["DockCellHeight"] is not double current || Math.Abs(current - cell) >= 0.5)
            Application.Current.Resources["DockCellHeight"] = cell;
        var height = Math.Max(cell + _dockChrome,
            (_replacementSession?.NativeReservedDepth ?? 0) - DockSurface.Margin.Bottom);
        if (Math.Abs(DockSurface.Height - height) < 0.5) return;
        DockSurface.Height = height;
        if (_replacementSession is null) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => SyncDockStrip(notify: true)); // the strip follows the dock's depth
        // Reserve the fitted height after the current AppBar layout has finished.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => _replacementSession?.RefreshPosition());
    }

    /// <summary>
    /// Widget tiles in the dock stand as tall as the dock allows (a narrow row shrinks them, but not their height),
    /// so a full dock has no empty band above and below them.
    /// </summary>
    private void FillDockHeight()
    {
        var scale = _dockWidgetScale * (WidgetsInDock ? TaskbarReplacementSession.Scale : 1);
        if (!WidgetsInDock || scale <= 0 || Application.Current.Resources["DockCellHeight"] is not double cell)
        {
            WidgetHost.Resources.Remove("WidgetTileHeight");
            return;
        }
        var standard = (double)Application.Current.Resources["WidgetTileHeight"];
        var tall = Math.Max(standard, Math.Round((cell - 10) * 0.75 / scale, 1));
        if (WidgetHost.Resources["WidgetTileHeight"] is double now && Math.Abs(now - tall) < 0.5) return;
        WidgetHost.Resources["WidgetTileHeight"] = tall;
    }

    private readonly SteadyValue _fitScale = new(), _fitCell = new();
    private readonly ScaleTransform _rowFitTransform = new();
    private double _rowFit = 1;
    private System.Windows.Threading.DispatcherTimer? _fitRetry;

    /// <summary>
    /// Keeps the dock from breathing: a tray icon coming or going, or a clock changing its width, must not make every
    /// icon grow and shrink. A value shrinks at once when it has to (down to a step), but grows again only when there
    /// is a clear step of room that has also lasted for a while.
    /// </summary>
    internal sealed class SteadyValue
    {
        public double Kept = double.NaN;
        public bool Waiting;
        private long _shrunkAt = long.MinValue / 2;

        public double Fit(double wanted, double step, double max, long now, long holdMilliseconds = 30000)
        {
            Waiting = false;
            var down = wanted >= max - 1e-6 ? max : Math.Round(Math.Floor(wanted / step + 1e-9) * step, 4);
            if (double.IsNaN(Kept)) Kept = down;
            else if (down < Kept) { Kept = down; _shrunkAt = now; }
            else if (down > Kept)
            {
                if (now - _shrunkAt >= holdMilliseconds) Kept = down;
                else Waiting = true;
            }
            return Kept;
        }
    }

    private void RefitLater(object? sender, EventArgs e)
    {
        _fitRetry?.Stop();
        ResizeDockToContent();
        _replacementSession?.RefreshPosition();
    }

    private void ResizeDockToContent()
    {
        // Fit cells explicitly; a Viewbox would scale every control after transient layout changes.
        var work = SystemParameters.WorkArea;
        var availableWidth = _dockArea.Width > 0 ? _dockArea.Width : DockGeometry.Vertical ? work.Height : work.Width;
        var count = Math.Max(1, 7 + _pinnedApps.Count + _runningApps.Count + _recentApps.Count); // Start, AppGrid, two desktop tiles, bell, downloads, bin
        var frameWidth = DockSurface.Padding.Left + DockSurface.Padding.Right
            + DockSurface.Margin.Left + DockSurface.Margin.Right + 12;
        var statusWidth = string.IsNullOrEmpty(StatusText.Text) ? 0 : 296;
        // Every widget stays in the dock: when the row is too wide, everything shrinks together (see _rowFit below).
        _widgetBar.FitDock(double.PositiveInfinity);
        WidgetHost.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var widgetWidth = WidgetHost.DesiredSize.Width / _dockWidgetScale;
        var fullCell = _tileSizeForHeight + 8;
        double cellSize;
        var widgetScale = 1.0;
        if (WidgetsInDock && widgetWidth > 0)
        {
            // Widgets in the dock: when the row does not fit, icons and widgets shrink together, so they stay in
            // proportion (instead of the icons alone getting small next to full-size widgets).
            // Room is kept for the magnified icons pushing their neighbours apart, so the ends never leave the screen.
            var room = availableWidth - frameWidth - statusWidth;
            var spread = ((double)FindResource("DockHoverScale") - 1) * 3.2;
            widgetScale = _fitScale.Fit(Math.Clamp(room / (widgetWidth + (count + spread) * fullCell), 0.5, 1), 0.05, 1, Environment.TickCount64);
            room -= spread * fullCell * widgetScale;
            cellSize = _fitCell.Fit(Math.Max(24, Math.Min(fullCell * widgetScale, (room - widgetWidth * widgetScale) / count)), 2, fullCell * widgetScale, Environment.TickCount64);
        }
        else
        {
            // Tiles sit 8 DIP apart; with many apps and widgets the tiles shrink to fit.
            cellSize = _fitCell.Fit(Math.Min(fullCell, Math.Max(24, (availableWidth - frameWidth - statusWidth - widgetWidth) / count)), 2, fullCell, Environment.TickCount64);
        }
        if (_fitScale.Waiting || _fitCell.Waiting)
        {
            // Room came back, but it may be a tray icon that only blinked: look again once it has lasted.
            _fitRetry ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(31) };
            _fitRetry.Tick -= RefitLater;
            _fitRetry.Tick += RefitLater;
            _fitRetry.Start();
        }
        SetDockWidgetScale(widgetScale);
        FillDockHeight();
        var fitNote = $"{count}|{Math.Round(widgetWidth)}|{Math.Round(availableWidth)}|{widgetScale:0.00}|{cellSize:0.0}|{_tileSizeForHeight}";
        // The widgets' width moves with their content (clock, speeds): it is not a new layout on its own.
        if (LayoutLines.Worth($"{count}|{widgetWidth > 0}|{Math.Round(availableWidth)}|{widgetScale:0.00}|{cellSize:0.0}|{_tileSizeForHeight}"))
        {
            Services.AppLog.Write("Dock sığdırma (simge|widget gen.|alan|widget ölçek|hücre|tam simge): " + fitNote);
        }
        var previousCell = Application.Current.Resources["DockCellSize"] is double cell ? cell : double.NaN;
        if (Math.Abs(previousCell - cellSize) > 0.01)
        {
            // Geometry changed: drop any magnification so it is recomputed against the new cells.
            ResetMagnification();
            Application.Current.Resources["DockCellSize"] = cellSize;
        }
        var fittedTile = Math.Max(20, Math.Min(_tileSizeForHeight, cellSize - 6));
        if (Application.Current.Resources["DockTileSize"] is not double tile || Math.Abs(tile - fittedTile) > 0.01)
            ApplyTileSize(fittedTile);
        FitDockHeight();
        FillDockHeight();
        // A new tile size reaches the tiles through resources: lay them out first, or the row is measured at the old size.
        DockRow.InvalidateMeasure();
        UpdateLayout();
        DockRow.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        // Widgets refresh every second (clock); keep an active magnification and measure around it.
        var magnifiedExtra = GetAllDockButtons()
            .Where(b => b.IsVisible && !double.IsNaN(b.Width))
            .Sum(b => Math.Max(0, b.Width - cellSize));
        var padding = DockSurface.Padding;
        var margin = DockSurface.Margin;
        var border = DockSurface.BorderThickness;
        var chrome = padding.Left + padding.Right + margin.Left + margin.Right + border.Left + border.Right;
        var naturalWidth = Math.Max(1, DockRow.DesiredSize.Width / _rowFit - magnifiedExtra);
        var newFit = Math.Min(1, Math.Max(1, availableWidth - chrome - 1) / naturalWidth);
        if (Math.Abs(newFit - _rowFit) > 0.0001)
        {
            ResetMagnification();
            magnifiedExtra = 0;
            _rowFit = newFit;
            _rowFitTransform.ScaleX = _rowFitTransform.ScaleY = newFit;
            DockRow.LayoutTransform = newFit < 1 ? _rowFitTransform : Transform.Identity;
        }
        var desiredWidth = Math.Ceiling(naturalWidth * _rowFit + chrome);
        var maximumWidth = Math.Max(16, availableWidth);
        var dockWidth = Math.Clamp(desiredWidth, 16, maximumWidth);
        _baseSurfaceWidth = Math.Max(16, dockWidth - margin.Left - margin.Right);
        DockSurface.BeginAnimation(WidthProperty, null);
        DockSurface.Width = Math.Min(Math.Max(16, maximumWidth - margin.Left - margin.Right), _baseSurfaceWidth + magnifiedExtra);
        if (_dockArea.Width <= 0 && !DockGeometry.Vertical) Width = dockWidth;
    }

    internal static bool ExcludeFromTaskSwitcher(nint windowHandle)
    {
        Marshal.SetLastPInvokeError(0);
        var currentStyle = GetWindowLongPtr(windowHandle, GwlExStyle);
        if (currentStyle == 0 && Marshal.GetLastPInvokeError() != 0)
        {
            return false;
        }

        var style = new nint((currentStyle.ToInt64() | WsExToolWindow) & ~WsExAppWindow);
        if (style != currentStyle)
        {
            Marshal.SetLastPInvokeError(0);
            var previousStyle = SetWindowLongPtr(windowHandle, GwlExStyle, style);
            if (previousStyle == 0 && Marshal.GetLastPInvokeError() != 0)
            {
                return false;
            }
        }

        return SetWindowPos(windowHandle, 0, 0, 0, 0, 0,
            SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    private void ExitDockhaven_Click(object sender, RoutedEventArgs e)
    {
        ((App)Application.Current).ExitFromMenu();
    }

    internal string? RestoreWindowsTaskbar()
    {
        _replacementWanted = false;
        _taskbarWait?.Stop();
        _taskbarWait = null;
        var session = _replacementSession;
        if (session is null) return null;
        var error = session.Stop();
        if (session.IsActive) return error;
        session.OperationFailed -= ShowStatus;
        session.LayoutChanged -= ApplyTaskbarLayout;
        session.FullScreenChanged -= OnFullScreenChanged;
        session.Dispose();
        _replacementSession = null;
        ApplyNumberKeys(); // the taskbar is back: Win+number is Windows' again
        TrayHost.Shared.Stop();
        PositionDock();
        return error;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        Services.AppLog.Write("Dock penceresi kapanıyor:" + Environment.NewLine + Environment.StackTrace);
        var error = RestoreWindowsTaskbar();
        if (_replacementSession?.IsActive == true)
        {
            e.Cancel = true;
            ShowStatus(error ?? "Windows görev çubuğu geri yüklenemedi. Uygulama açık bırakıldı.");
            return;
        }

        if (error is not null) Trace.TraceWarning(error);
    }

    private void WidgetPopupClosed(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => _autoHideController?.EvaluateState(), DispatcherPriority.Background);

    private void Window_Closed(object? sender, EventArgs e)
    {
        Widgets.WidgetPopup.AnyClosed -= WidgetPopupClosed;
        TrayHost.Shared.Stop();
        _preferences.Changed -= Preferences_Changed;
        PowerSaver.Changed -= PowerSaver_Changed;
        SessionPause.Changed -= SessionPause_Changed;
        SystemParameters.StaticPropertyChanged -= SystemParameters_Changed;
        _settingsWindow?.CloseForShutdown();
        if (Application.Current is App { Placement: { } rulesSource }) rulesSource.RulesChanged -= AppRulesChanged;
        _altTab?.Dispose();
        _altTab = null;
        StopNumberKeys();
        _numberKeys?.Dispose();
        _jumpListLoad?.Cancel();
        _jumpListLoad?.Dispose();
        if (_openContextMenu is not null) _openContextMenu.IsOpen = false;
        _openContextMenu = null;
        _magnifiedIcons.Clear();
        _desktopStartupWatch?.Stop();
        ApplyDesktopIcons(false);
        _widgetBar.LayoutInvalidated -= WidgetBar_LayoutInvalidated;
        _widgetBar.SettingsRequested -= WidgetBar_SettingsRequested;
        DisposeTopBar();
        DisposeDesktopWidgets();
        DisposeNotifications();
        DisposeExtras();
        DesktopWallpaper.Stop();
        LiveWallpaper.Override = null;
        LiveWallpaper.Stop();
        LiveWallpaper.SetFullScreenPaused(false);
        _widgetBar.Dispose();
        _source?.RemoveHook(WindowProc);
        _source = null;

        if (_windowTracker is not null)
        {
            _windowTracker.WindowsChanged -= WindowTracker_WindowsChanged;
            _windowTracker.ForegroundWindowChanged -= WindowTracker_ForegroundWindowChanged;
            _windowTracker.ForegroundFullScreenChanged -= SetFullScreenDecorationsPaused;
            UiWatchdog.FullScreen = false; // nobody tracks it any more
            _windowTracker.Dispose();
            _windowTracker = null;
        }

        _previewCloseTimer.Stop();
        _previewCloseTimer.Tick -= PreviewCloseTimer_Tick;
        _previewOpenTimer.Stop();
        _thumbnailPreview.PointerEntered -= ThumbnailPreview_PointerEntered;
        _thumbnailPreview.PointerLeft -= ThumbnailPreview_PointerLeft;
        _thumbnailPreview.PreviewClicked -= ThumbnailPreview_PreviewClicked;
        _thumbnailPreview.CloseRequested -= ThumbnailPreview_CloseRequested;
        _thumbnailPreview.Dispose();
        StopCaptionMinimizeHook();
        _genie.Dispose();
        _autoHideController?.Dispose();
        _autoHideController = null;
        _jumpLists.Dispose();
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint windowHandle, int index);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint windowHandle, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint windowHandle, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint windowHandle);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint windowHandle, int index, nint value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint windowHandle, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
    private static extern uint RegisterWindowMessage(string message);
}



