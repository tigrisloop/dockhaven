using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Dockhaven.Services;
using Velopack;

namespace Dockhaven;

public partial class App : Application
{
    private static bool _firstInstalledRun;

    [STAThread]
    public static void Main()
    {
        VelopackApp.Build()
            .SetAppUserModelId(Preferences.AppName)
            .SetAutoApplyOnStartup(false)
            .OnAfterInstallFastCallback(_ => AppInstallation.AfterInstall())
            .OnAfterUpdateFastCallback(_ => AppInstallation.CreateRecoveryShortcut())
            .OnBeforeUninstallFastCallback(_ => AppInstallation.BeforeUninstall())
            .OnFirstRun(_ => _firstInstalledRun = true)
            .Run();

        // The guard of a display change is this program too, with no window and no App: see Services/DisplayMode.cs.
        var commandLine = Environment.GetCommandLineArgs();
        if (DisplayMode.IsGuard(commandLine))
        {
            Environment.ExitCode = DisplayMode.RunGuard(commandLine);
            return;
        }

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    private readonly Dictionary<string, DockWindow> _docks = new();
    private readonly GenieAnimator _genie = new();
    private Mutex? _instance;
    private EventWaitHandle? _recoveryExit;
    private RegisteredWaitHandle? _recoveryListener;
    private CaptionGenie? _caption;
    private WindowsStartKey? _startKey;
    private MouseTools? _mouseTools;
    private bool _queued;
    private Settings? _settings;
    private string? _smokeReport;

    internal Preferences Prefs { get; private set; } = new();
    internal NativeWindowTracker Tracker { get; private set; } = null!;
    internal WindowPlacement Placement { get; private set; } = null!;
    internal GenieAnimator Genie => _genie;
    internal CaptionGenie Caption => _caption!;
    internal string T(string english, string arabic) => Prefs.Arabic ? arabic : UiText.Translate(english) ?? english;
    internal Latency Internet { get; } = new();
    internal DockWindow[] Docks => _docks.Values.ToArray();
    internal bool Smoke => _smokeReport is not null;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        GoldenGateWindowChrome.Register();
        // Every self-check runs on its own throw-away data folder, never on the settings of the dock in use.
        if (e.Args.FirstOrDefault() is { } first && first.StartsWith("--check", StringComparison.Ordinal) && !DataFolder.IsOverridden)
            Environment.SetEnvironmentVariable(DataFolder.Variable, DataFolder.NewTemporary());
        if (e.Args is ["--report-issue"])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Prefs = Preferences.Read();
            DiagnosticReport.Show(this);
            Shutdown();
            return;
        }
        if (e.Args is [var check, var report] && check is "--check-updater" or "--check-transfer-spike" or "--check-explorer-undo")
        {
            _smokeReport = report;
            Func<TextWriter, Task> run = check switch
            {
                "--check-updater" => Checks.CheckReleaseUpdater,
                "--check-explorer-undo" => Checks.RunExplorerUndo,
                _ => Checks.CheckFileTransfers
            };
            _ = RunStandaloneCheck(report, run);
            return;
        }
        if (e.Args is ["--preview-shot", var shotPath]) // draws the settings picture of the dock to a PNG, no window
        {
            var pv = new DockPreview { Width = 700, Background = System.Windows.Media.Brushes.Black };
            pv.Show(new Models.DockSettings(), 5);
            pv.Measure(new System.Windows.Size(700, 300)); pv.Arrange(new System.Windows.Rect(0, 0, 700, 300)); pv.UpdateLayout();
            for (var n = 0; n < 3; n++)
            {
                pv.UpdateLayout(); var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(700, (int)pv.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(pv);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var f = System.IO.File.Create(shotPath.Replace(".png", n + ".png"))) enc.Save(f);
                System.Threading.Thread.Sleep(600);
                pv.Show(new Models.DockSettings(), 5);
            }
            Shutdown(); return;
        }
        if (e.Args is ["--alttab-shot", var tabPath]) // renders the 3D switcher with test windows to PNGs, off screen
        {
            _ = Dispatcher.InvokeAsync(async () =>
            {
                AltTabSwitcher.TestOnlyOwn = true; FlipOverlay.TestNoCover = true;
                string[] colors = ["#1E88E5", "#E53935", "#43A047", "#FB8C00", "#8E24AA", "#00897B"];
                var windows = new List<System.Windows.Window>();
                for (var i = 0; i < colors.Length; i++)
                {
                    var w = new System.Windows.Window { Title = "Test window " + (i + 1), Left = -6000 + i * 40, Top = 40 + i * 30, Width = i % 2 == 0 ? 900 : 700, Height = 560, WindowStyle = System.Windows.WindowStyle.None,
                        Background = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(colors[i])!, ShowInTaskbar = true,
                        Content = new System.Windows.Controls.TextBlock { Text = "Window " + (i + 1), FontSize = 72, Foreground = System.Windows.Media.Brushes.White, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = System.Windows.VerticalAlignment.Center } };
                    w.Show(); windows.Add(w);
                }
                await Task.Delay(800);
                foreach (var style in new[] { "carousel", "cover", "flip", "fan", "stack", "grid" })
                {
                    var entries = AltTabSwitcher.Enumerate();
                    foreach (var entry in entries) entry.Picture = AltTabSwitcher.Capture(entry.Handle, 1280);
                    System.IO.File.AppendAllText(tabPath + ".txt", style + " " + entries.Count + " pics=" + entries.Count(x => x.Picture != null) + Environment.NewLine); var overlay = new FlipOverlay(entries, style, 1, _ => { }, _ => { }) { Left = -5000, Top = 0, Width = 1280, Height = 720 };
                    overlay.Show();
                    await Task.Delay(300); overlay.MoveTo(2); await Task.Delay(1500);
                    var content = (System.Windows.FrameworkElement)overlay.Content;
                    var frame = new System.Windows.Controls.Border { Width = 1280, Height = 720, Background = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(20, 30, 60), System.Windows.Media.Color.FromRgb(60, 20, 70), 35) };
                    frame.Measure(new System.Windows.Size(1280, 720)); frame.Arrange(new System.Windows.Rect(0, 0, 1280, 720));
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(frame); bmp.Render(content);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using (var f = System.IO.File.Create(tabPath.Replace(".png", "-" + style + ".png"))) enc.Save(f);
                    overlay.Close();
                }
                Shutdown();
            });
            return;
        }
        if (e.Args is ["--island-shot", var islandPath]) // renders the top island (collapsed, then open) to PNGs, off screen
        {
            _ = Dispatcher.InvokeAsync(async () =>
            {
                var island = new IslandWindow { Left = -4000, Top = 0 };
                island.Show();
                await Task.Delay(1500);
                for (var n = 0; n < 2; n++)
                {
                    if (n == 1) { typeof(IslandWindow).GetMethod("SetOpen", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(island, [true]); await Task.Delay(800); }
                    var el = (System.Windows.FrameworkElement)island.Content;
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)el.ActualWidth + 40, (int)el.ActualHeight + 40, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    var back = new System.Windows.Shapes.Rectangle { Width = el.ActualWidth + 40, Height = el.ActualHeight + 40, Fill = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Colors.SteelBlue, System.Windows.Media.Colors.Purple, 35) };
                    back.Measure(new System.Windows.Size(back.Width, back.Height)); back.Arrange(new System.Windows.Rect(0, 0, back.Width, back.Height));
                    bmp.Render(back); bmp.Render(el);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using (var f = System.IO.File.Create(islandPath.Replace(".png", n + ".png"))) enc.Save(f);
                }
                Shutdown();
            });
            return;
        }
        if (e.Args is ["--dump-text", var dumpPath]) { UiText.DumpEnglish(dumpPath); Shutdown(); return; } // template for translators
        // "--mcp": started by an MCP client (Claude Desktop, Claude Code) on stdin/stdout. No window; it only bridges to the running dock.
        if (e.Args is ["--mcp"])
        {
            var code = Task.Run(() => Dockhaven.Services.Mcp.McpTransport.RunBridgeAsync(Console.OpenStandardInput(), Console.OpenStandardOutput())).GetAwaiter().GetResult(); // off the UI thread: its awaits must not need it
            Environment.Exit(code);
            return;
        }
        _smokeReport = e.Args is ["--check", var output] ? output : null;
        if (!Smoke)
        {
            var migrating = AppInstallation.IsInstalled && e.Args is ["--restart", InnoMigration.RestartSwitch, var attemptId] &&
                Guid.TryParseExact(attemptId, "N", out var attempt) &&
                EventWaitHandle.TryOpenExisting(InnoMigration.ReadyEvent(attempt), out var ready) && SignalMigrationReady(ready);
            var created = false;
            for (var retry = 0; retry < (migrating ? 150 : e.Args.Contains("--restart") ? 30 : 1); retry++)
            {
                _instance?.Dispose();
                _instance = new Mutex(false, @"Local\Dockhaven", out created);
                if (created) break;
                Thread.Sleep(100);
            }
            if (!created)
            {
                _instance?.Dispose(); // let go before any message: a second copy waiting for its OK kept the dock from starting again
                _instance = null;
                // A second copy used to quit without a word, which looks like a crash. Say why (the copy that is already running keeps going).
                AppLog.Write($"Dockhaven was already running, so a second copy{(e.Args.Contains("--restart") ? " (a restart)" : "")} stopped at once; the running dock goes on.");
                if (e.Args.Length == 0)
                {
                    MessageBox.Show("Dockhaven is already running.\nدوكهافن قيد التشغيل بالفعل.\nDockhaven zaten çalışıyor.", "Dockhaven", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                Shutdown(); return;
            }
            _recoveryExit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Dockhaven.Recovery.Exit");
            _recoveryListener = ThreadPool.RegisterWaitForSingleObject(_recoveryExit,
                (_, _) => Dispatcher.BeginInvoke(() => ExitDock("Dockhaven Recovery asked it to close",
                    "Dockhaven Recovery (its button, or an uninstaller, installer or script running it with --restore-taskbar)")), null, Timeout.Infinite, false);
            StartExitRecord();
            _ = Task.Run(Services.Ai.LocalWhisper.Shared.DeleteRecordings); // a crash or a kill can leave what was said
            Prefs = Preferences.Read();
            TaskbarReplacementSession.RestoreAfterCrash();
            Services.CursorControl.RecoverAfterCrash(); // a dock that was ended may have left the pointer hidden
            Services.SleepVolumes.Shared.RecoverAfterCrash(); // or a player quiet, ended during a sleep timer's fade
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                if (!args.IsTerminating) return;
                Exits?.Closing($"an unhandled {args.ExceptionObject.GetType().Name}", "Dockhaven itself (a crash)", "no");
                AppLog.Write("Unhandled error: " + args.ExceptionObject);
                if (args.ExceptionObject is Exception exception) DiagnosticReport.Capture(exception);
                TaskbarReplacementSession.RestoreAfterCrash();
                Services.CursorControl.RecoverAfterCrash();
            };
            // An async void handler that hits a full disk, a vanished drive or a refused permission must not close the dock; a real bug still does.
            DispatcherUnhandledException += (_, args) =>
            {
                if (IsRecoverable(args.Exception)) AppLog.Write($"Recovered from {args.Exception.GetType().Name}: {args.Exception.Message}");
                else if (_cardErrors.Allow(args.Exception, Environment.TickCount64))
                {
                    AppLog.Write("Kept running after an error in one part of the window: " + args.Exception);
                    DiagnosticReport.Capture(args.Exception);
                }
                else return;
                args.Handled = true;
            };
            // Before anything saves settings: saved settings are how a returning user is recognised.
            CompleteFirstInstall(e.Args.Contains(InnoMigration.RestartSwitch));
            if (_exiting) return; // closed while the question was open
        }
        else Prefs.Screen = "all";
        WeakPc.LimitFrameRate();
        Tracker = new NativeWindowTracker(Dispatcher);
        Placement = new(this);
        Placement.RulesChanged += () => { foreach (var dock in _docks.Values) dock.RefreshItems(); };
        Tracker.WindowsChanged += (_, windows) =>
        {
            Placement.TrackWindows(windows);
            foreach (var dock in _docks.Values) dock.RefreshItems();
        };
        Tracker.ForegroundWindowChanged += window =>
        {
            LastForeground = window;
            foreach (var dock in _docks.Values) dock.RefreshGlass();
        };
        try { Tracker.Start(0); }
        catch (InvalidOperationException ex) { Trace.WriteLine(ex); }

        _caption = new CaptionGenie(_genie, Dispatcher, FindGenieTarget);
        // The compact dock honours the glass quality too (Solid, Windows transparency off, battery saver): load it before any dock is built.
        GlassQuality.Hook();
        GlassQuality.Set(FeaturePreferences.Current.GlassQuality);
        SyncDisplays();
        ApplyOptions();
        // Not needed to show the dock: start 10 seconds later so the first seconds are spent on the dock itself.
        AfterStartup(() => { MemorySaver.Start(Dispatcher); UsbStorage.StartWatching(Dispatcher); });
        StartAttentionBounce();
        StartFileNameIndex();
        StartSlideBack();
        if (!Smoke)
        {
            UsbToast.Attach(() => FeaturePreferences.Current.WidgetOptions.NotificationBanners);
            SyncUsbToasts();
        }
        if (!Smoke)
        {
            _reminder = new PrayerReminder(this);
            SessionPause.Start();
            BackgroundPower.Follow(Dispatcher);
            RamadanHost.AskOncePerRamadan(this);
            StageRecovery.RecoverAfterCrash();
            GenieRecovery.RecoverAfterCrash();
            Services.WindowMover.Shared.RecoverAfterCrash();
            StartDesktopReveal(); // after the recovery: what an earlier run left aside is back before the next click
            _startKey = BindStartKey();
            _quickLook = new();
            _quickLook.Apply(FeaturePreferences.Current.QuickLook);
            FeaturePreferences.Changed += (_, _) => _quickLook.Apply(FeaturePreferences.Current.QuickLook);
            StartSnippets();
            StartDeskShelves();
            StartShortcutSheet();
            StartAppUpdates();
            StartScreenTime();
            _corners = new(Dispatcher);
            _corners.Apply(FeaturePreferences.Current.ScreenCorners);
            FeaturePreferences.Changed += (_, _) => _corners.Apply(FeaturePreferences.Current.ScreenCorners);
            _mouseTools = Services.MouseTools.Create(Dispatcher);
            _mouseTools.Apply(FeaturePreferences.Current.MouseTools);
            FeaturePreferences.Changed += (_, _) => _mouseTools.Apply(FeaturePreferences.Current.MouseTools);
            // With Windows' own Start chosen there is no keyboard hook for it.
            FeaturePreferences.Changed += (_, _) => _startKey?.Listen(!FeaturePreferences.Current.UseWindowsStart);
        }
        Placement.Initialize();
        StartTiling(); // after the recovery above: an earlier run's windows are back before any is tiled
        Shortcuts = Services.ShortcutHost.Start(this);
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        SystemEvents.UserPreferenceChanged += PreferenceChanged;
        if (Smoke) RunChecks(_smokeReport!);
        else if (e.Args.Contains("--settings")) _ = Dispatcher.InvokeAsync(async () => { await Task.Delay(3500); if (FeatureDock is { } dock) dock.OpenFeatureSettings(); else ShowSettings(); }); // open Settings at start
        if (!Smoke)
        {
            if (AppInstallation.IsInstalled && File.Exists(InnoMigration.PendingCleanup))
                _ = Dispatcher.InvokeAsync(FinishInnoMigrationAsync, DispatcherPriority.ApplicationIdle);
        }
        _cardErrors.Started = true;
        if (!Smoke) Services.UiWatchdog.Start(Dispatcher); // last: the start itself is not watched
    }

    private static bool SignalMigrationReady(EventWaitHandle ready)
    {
        using (ready) return ready.Set();
    }

    /// <summary>Runs <paramref name="action"/> 10 seconds after start (at once in the self-test, which has no waiting time to spare).</summary>
    private void AfterStartup(Action action)
    {
        if (Smoke) { action(); return; }
        var timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += (_, _) => { timer.Stop(); if (!_exiting) action(); };
        timer.Start();
    }

    private PrayerReminder? _reminder;
    private NotificationBanner? _compactNotifications;

    private void SyncCompactNotifications()
    {
        if (Smoke) return;
        var feed = Services.Notifications.NotificationFeed.Shared;
        if (_featureDock is null)
        {
            if (_compactNotifications is not null) return;
            _compactNotifications = new();
            _compactNotifications.Opened += feed.Remove;
            feed.Arrived += PresentCompactNotifications;
            NotificationCenter.Settings = () => FeaturePreferences.Current.WidgetOptions;
            NotificationCenter.Update = action => FeaturePreferences.Save(FeaturePreferences.Current with
                { Widgets = action(FeaturePreferences.Current.WidgetOptions) });
            // Control Center has a shortcut here too; without the full dock's window nobody else wires it.
            ControlCenter.OpenAppSettings = () => ShowSettings();
            ControlCenter.LayoutSource = () => FeaturePreferences.Current.ControlCenterLayout;
            ControlCenter.SaveLayout = layout => FeaturePreferences.Save(FeaturePreferences.Current with { ControlCenterLayout = layout });
            feed.Start();
        }
        else StopCompactNotifications();
    }

    private void PresentCompactNotifications(IReadOnlyList<Services.Notifications.AppNotification> notifications)
    {
        // The same plan as the full dock: quiet mode, the one-line style and "hide message text" apply here too.
        var plan = Services.Notifications.QuietMode.Plan(FeaturePreferences.Current.WidgetOptions, DateTime.Now, NotificationBanner.IsFullScreenAppInFront());
        if (plan.Banner) _compactNotifications?.Present(notifications, plan.OneLine, plan.HideText);
    }

    private void StopCompactNotifications()
    {
        if (_compactNotifications is null) return;
        Services.Notifications.NotificationFeed.Shared.Arrived -= PresentCompactNotifications;
        _compactNotifications.Close();
        _compactNotifications = null;
    }
    internal WindowsStartKey BindStartKey()
    {
        var preferences = FeaturePreferences;
        return new(Dispatcher, () => !_exiting && !preferences.Current.UseWindowsStart && _shortcutSheet?.TookWindowsKey != true &&
            (_featureDock is not null || _docks.Count > 0), () => OpenKeyboardStart(), on: !preferences.Current.UseWindowsStart);
    }

    /// <summary>The Windows key and the Start button follow the chosen Start menu; a recorded shortcut asks for Dockhaven's own.</summary>
    internal static bool OpensWindowsStart(Models.DockSettings settings, bool dockhaven) => settings.UseWindowsStart && !dockhaven;

    internal void OpenKeyboardStart(bool dockhaven = false)
    {
        var monitor = Displays.MonitorFromWindow(GetForegroundWindow(), 2);
        if (Prefs.KeyboardStartDisplay != "active")
        {
            var displays = Displays.Read();
            monitor = displays.FirstOrDefault(d => d.Key == Prefs.KeyboardStartDisplay).Handle;
            if (monitor == 0) monitor = displays.FirstOrDefault(d => d.Primary).Handle;
        }
        var compact = _docks.Values.FirstOrDefault(dock => dock.Display.Handle == monitor);
        if (compact is not null) compact.OpenStart(dockhaven);
        else if (_featureDock is { } full) full.OpenKeyboardStart(dockhaven);
        else _docks.Values.FirstOrDefault()?.OpenStart(dockhaven);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    internal nint LastForeground { get; private set; }
    private Rect? FindGenieTarget(nint hwnd)
    {
        var monitor = Displays.MonitorFromWindow(hwnd, 2);
        return _docks.Values.OrderByDescending(d => d.Display.Handle == monitor)
            .Select(d => d.GetGenieTarget(hwnd)).FirstOrDefault(rect => rect is not null);
    }

    internal void Change(Action action)
    {
        var wasArabic = Prefs.Arabic;
        action();
        if (Prefs.Arabic != wasArabic && _featureDock is not null)
            FeaturePreferences.Save(FeaturePreferences.Current with
            {
                Language = Prefs.Arabic ? Models.AppLanguage.Arabic : Models.AppLanguage.English
            });
        SaveCompactPreferences();
        SyncDisplays();
        ApplyOptions();
    }

    private void SaveCompactPreferences()
    {
        if (Smoke) return;
        try { Prefs.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file held since start fails every save; one box is enough.
            if (!UnreadableFile.Tell(Preferences.PathOnDisk)) return;
            var text = T("Settings could not be saved. Changes apply until Dockhaven exits.", "تعذّر حفظ الإعدادات. ستبقى التغييرات حتى إغلاق Dockhaven.");
            // Queued: a modal box inside OnStartup would hold back the dock and the Start key until it is closed.
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => MessageBox.Show(text, "Dockhaven"));
        }
    }

    /// <summary>The USB device watcher runs only while notification banners are on, so it costs nothing otherwise.</summary>
    internal void SyncUsbToasts()
    {
        if (Smoke) return;
        if (FeaturePreferences.Current.WidgetOptions.NotificationBanners) UsbDeviceWatcher.Start(Dispatcher);
        else UsbDeviceWatcher.Stop();
        SyncBluetoothToast();
    }

    /// <summary>The Bluetooth watcher runs only while its switch is on (on by default).</summary>
    internal void SyncBluetoothToast()
    {
        if (Smoke) return;
        if (FeaturePreferences.Current.BluetoothToast) BluetoothWatcher.Start(Dispatcher, () => FeaturePreferences.Current.BluetoothToast);
        else BluetoothWatcher.Stop();
    }

    private void ApplyOptions()
    {
        using var busy = UiWatchdog.Doing(UiWork.Options);
        SyncUpdateSchedule();
        SyncUsbToasts();
        if (_featureDock is null)
            UiText.Current.SetLanguage(Prefs.Arabic ? Models.AppLanguage.Arabic : Models.AppLanguage.English);
        _caption?.SetEnabled(Prefs.Genie && _featureDock is null && SystemParameters.ClientAreaAnimation);
        Internet.SetEnabled(Prefs.Internet);
        MacIconPack.Enabled = FeaturePreferences.Current.MacIconPack;
        (_featureDock as MainWindow)?.ApplyRunningMarks();
        foreach (var dock in _docks.Values) dock.ApplyOptions();
    }

    /// <summary>Opens Settings; with <paramref name="feature"/> (a <see cref="FeaturePage"/> id) at that feature's place.</summary>
    internal void ShowSettings(string? feature = null)
    {
        using var busy = UiWatchdog.Doing(UiWork.Settings);
        // One settings window: the full one whenever the full dock is running.
        if (FeatureDock is { } dock) { dock.OpenFeatureSettings(feature); return; }
        if (_settings is null)
        {
            _settings = new(this);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        _settings.Activate();
    }

    private void DisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        Placement.TopologyChanged();
        QueueDisplays();
    });
    private void PreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(QueueDisplays);

    internal void QueueDisplays()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _queued = false;
            SyncDisplays();
            ApplyOptions();
        });
    }

    private void SyncDisplays()
    {
        using var busy = UiWatchdog.Doing(UiWork.Docks);
        var displays = Displays.Read();
        SyncFeatureDock();
        var desired = Displays.Select(displays, Prefs.Screen);
        var target = displays.FirstOrDefault(d => d.Key == Prefs.KeyboardStartDisplay);
        if (target.Handle != 0 && !desired.Contains(target)) desired = [.. desired, target];
        if (_featureDock is not null)
            desired = desired.Where(display => !display.Primary).ToArray();
        foreach (var key in _docks.Keys.Except(desired.Select(d => d.Id)).ToArray())
        {
            _docks[key].Close();
            _docks.Remove(key);
        }
        foreach (var display in desired)
        {
            if (!_docks.TryGetValue(display.Id, out var dock))
            {
                dock = new(this, display);
                _docks.Add(display.Id, dock);
                new WindowInteropHelper(dock).EnsureHandle();
                dock.Reposition();
                dock.Show();
                if (_featureDock is MainWindow { FullScreenInFront: true }) dock.SetFullScreen(true);
            }
            dock.Display = display;
            dock.Reposition();
        }
        _settings?.RefreshDisplays(displays);
        SyncCompactNotifications();
    }

    /// <summary>WPF's own path, at the question and not at the end. The dock only takes it when <see cref="SessionEndWatch"/> found no window.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        using var busy = UiWatchdog.Doing(UiWork.Exit);
        _exiting = _sessionAsked = true;
        LogSessionEnd(e.ReasonSessionEnding);
        _featureDock?.RestoreWindowsTaskbar(); // first: Windows may end the program while the memo is still being written
        Services.SleepTimer.Shared.Dispose(); // a player caught fading gets its volume back
        Services.VoiceRecorder.SaveBeforeExit(Services.VoiceRecorder.SessionEndLimit, Services.DisplayMode.GoBackNow);
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        using var busy = UiWatchdog.Doing(UiWork.Exit);
        LogExit(e.ApplicationExitCode);
        Services.MediaOutput.CancelAll(TimeSpan.FromSeconds(5)); // no unfinished picture or video stays behind
        Services.SleepTimer.Shared.Dispose(); // a player caught fading gets its volume back
        _tiling?.Shutdown(_sessionOver || _sessionAsked); // before the shared restore: it lets go of its windows
        Services.WindowMover.PutBackOnExit(_sessionOver || _sessionAsked);
        _sessionEnd?.Dispose();
        _startKey?.Dispose();
        _mouseTools?.Dispose();
        _snippets?.Dispose();
        DeskShelves?.Dispose();
        Shortcuts?.Dispose();
        if (Exits is not null) Services.Ai.LocalWhisper.Shared.DeleteRecordings(); // the copy that ran the dock
        KeepAwake.Stop(notify: false);
        _sunTheme?.Dispose();
        _accentWatcher?.Dispose();
        _hotCorners?.Dispose();
        _musicTint?.Dispose();
        _corners?.Dispose();
        _quickLook?.Dispose();
        _lowBattery?.Dispose();
        DockProfiles?.Dispose();
        _mcp?.Dispose();
        _exiting = true;
        _updateTimer?.Stop();
        SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        SystemEvents.UserPreferenceChanged -= PreferenceChanged;
        _caption?.Dispose();
        _genie.Dispose();
        Services.WindowOpacity.PutBackOnExit(_sessionOver || _sessionAsked); // after the animations have given their windows back
        Internet.Dispose();
        UsbStorage.StopWatching();
        UsbDeviceWatcher.Stop();
        BluetoothWatcher.Stop();
        StopCompactNotifications();
        if (!Smoke) Services.Notifications.NotificationFeed.Shared.Dispose();
        Placement?.Dispose();
        Tracker?.Dispose();
        _recoveryListener?.Unregister(null);
        _recoveryExit?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
        if (_restartRequested && AppInstallation.LaunchPath is { } executable)
            Relaunch(executable, message => MessageBox.Show(message, "Dockhaven", MessageBoxButton.OK, MessageBoxImage.Warning));
        LeaveAfterSessionEnd();
    }

    private readonly CardErrors _cardErrors = new();

    /// <summary>
    /// A click that builds a card wrongly (WPF answers with InvalidOperationException: "already the child of another element", "the window is
    /// closing") spoils that card, not the dock: most of the dock's crashes were exactly this. The dock goes on, but not when it keeps
    /// happening: the third one within a minute closes it as before. An error while starting always closes it: there may be no dock yet,
    /// and a program without one would only answer "already running" to the next start.
    /// </summary>
    internal sealed class CardErrors
    {
        private readonly Queue<long> _recent = new();
        internal bool Started { get; set; }

        internal bool Allow(Exception exception, long now)
        {
            if (!Started || exception.GetType() != typeof(InvalidOperationException)) return false;
            while (_recent.TryPeek(out var first) && now - first > 60_000) _recent.Dequeue();
            _recent.Enqueue(now);
            return _recent.Count < 3;
        }
    }

    /// <summary>Errors that come from the PC and its files (not from a mistake in Dockhaven): they are logged and the app keeps running.</summary>
    internal static bool IsRecoverable(Exception exception) => exception is IOException or UnauthorizedAccessException or
        System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException or System.Net.Http.HttpRequestException or
        OperationCanceledException;

    private async Task RunStandaloneCheck(string report, Func<TextWriter, Task> check)
    {
        try
        {
            using var log = File.CreateText(report);
            await check(log);
            Shutdown();
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            try { File.AppendAllText(report, $"FAIL {ex}{Environment.NewLine}"); }
            catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException) { Trace.WriteLine(writeError); }
            Shutdown(1);
        }
    }

    private async void RunChecks(string report)
    {
        // The checks start from the compact dock (one window per display); the full dock is the default for users.
        // A crash inside a check must say where, not just end the report.
        DispatcherUnhandledException += (_, e) => { try { File.AppendAllText(report, "UNHANDLED " + e.Exception + Environment.NewLine); } catch (IOException) { } };
        try
        {
            Change(() => { Prefs.AdvancedDock = false; Prefs.Glass = false; Prefs.Genie = false; Prefs.Internet = false; });
            await Task.Delay(600);
            FeaturePreferences.Save(FeaturePreferences.Current with
            {
                Magnify = false, MagnifyScale = 1.85, DockScale = 1.0, LiveDockGlass = false, WidgetPlacement = Models.WidgetPlacement.TopBar,
                SurfaceOpacity = 0.9, BatterySaverAuto = false, HideDesktopIcons = true, Widgets = new Models.WidgetSettings()
            });
            await Task.Delay(300);
            await Checks.Run(this, report);
            Shutdown();
        }
        catch (Exception ex) { File.AppendAllText(report, ex.ToString()); Shutdown(1); }
    }
}


