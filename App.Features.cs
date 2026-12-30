using System.IO;
using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

public partial class App
{
    private ApplicationPreferences? _featurePreferences;
    internal static string DataDirectory => DataFolder.Root;
    private MainWindow? _featureDock;
    private SunTheme? _sunTheme;
    private WallpaperAccentWatcher? _accentWatcher;
    private HotCornerHost? _hotCorners;
    private MusicTintWatcher? _musicTint;
    private CornerWindows? _corners;
    private QuickLookHost? _quickLook;
    private LowBatteryWatcher? _lowBattery;
    private Dockhaven.Services.Mcp.McpHost? _mcp;
    internal DockProfileHost? DockProfiles { get; private set; }
    /// <summary>Look at the sun again (the saved city or the switch changed).</summary>
    internal void RefreshSunTheme() => _sunTheme?.Refresh();
    private bool _exiting;
    private bool _restartRequested;
    internal MainWindow? FeatureDock => _featureDock;

    /// <summary>The global shortcuts of both docks.</summary>
    internal ShortcutHost? Shortcuts { get; private set; }

    /// <summary>The settings if something has read them already: a text that only wants to name a shortcut must not load them.</summary>
    internal ApplicationPreferences? LoadedPreferences => _featurePreferences;

    /// <summary>Opens a workspace and says what was placed, what was left because it was already open, and what failed.</summary>
    internal async void RunWorkspace(string id, bool openAgain)
    {
        if (Workspaces.Find(FeaturePreferences.Current.Workspaces, id) is not { } workspace || Tracker is null) return;
        if (workspace.Members.Count == 0) { Widgets.Ui.ShowHud("IconApps", UiText.Format("WorkspaceEmpty", workspace.Name)); return; }
        Widgets.Ui.ShowHud("IconApps", UiText.Format("WorkspaceOpening", workspace.Name));
        IReadOnlyList<WorkspaceOutcome> outcomes;
        try { outcomes = await Workspaces.OpenAsync(workspace, openAgain, Tracker); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Write("Workspace failed: " + ex.Message);
            Widgets.Ui.ShowHud("IconApps", UiText.Format("WorkspaceError", workspace.Name));
            return;
        }
        if (outcomes.Count == 0) return;   // another workspace was still opening
        var (placed, skipped, failed) = Workspaces.Summary(outcomes);
        var text = UiText.Format("WorkspaceDone", workspace.Name, placed, skipped);
        if (failed.Count > 0) text += "\n" + UiText.Format("WorkspaceFailed", string.Join(", ", failed));
        Widgets.Ui.ShowHud("IconApps", text);
    }

    internal ApplicationPreferences FeaturePreferences
    {
        get
        {
            if (_featurePreferences is null)
            {
                _featurePreferences = new(new DockSettingsStore());
                _featurePreferences.Changed += FeatureLanguageChanged;
            }
            return _featurePreferences;
        }
    }

    private void FeatureLanguageChanged(object? sender, EventArgs e)
    {
        if (_featureDock is null) return;
        var arabic = FeaturePreferences.Current.Language == AppLanguage.Arabic;
        if (Prefs.Arabic == arabic) return;
        Prefs.Arabic = arabic;
        SaveCompactPreferences();
        _settings?.RefreshLanguage();
        ApplyOptions();
    }
    public bool SoftwareRendering => System.Windows.Media.RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly;
    public static bool Shadows => Current is not App { SoftwareRendering: true };

    internal void PinSearchResult(string path, string title)
    {
        if (_featureDock is not null) _featureDock.PinSearchResult(path, title);
        else _docks.Values.FirstOrDefault()?.PinTarget(path, title);
    }

    /// <summary>
    /// Whether the full dock's settings are written now from the compact dock's. Not while those are held: their defaults would be
    /// copied, and the file that then exists stops the person's own pins from ever moving over.
    /// </summary>
    internal static bool CopiesIntoFullDock(string fullDockFile, string compactFile) =>
        !File.Exists(fullDockFile) && !UnreadableFile.Holds(compactFile);

    internal void SyncFeatureDock()
    {
        if (!Prefs.AdvancedDock)
        {
            _featureDock?.Close();
            if (_featureDock is null) TakeMessages(); // at the start, and after the full dock: its handler leads nowhere then
            return;
        }

        if (_featureDock is not null) return;
        var features = FeaturePreferences;
        if (CopiesIntoFullDock(Path.Combine(DataDirectory, "feature-settings.json"), Preferences.PathOnDisk))
        {
            features.Save(features.Current with
            {
                Language = Prefs.Arabic ? AppLanguage.Arabic : AppLanguage.English,
                HideDesktopIcons = false,
                LiveDockGlass = Prefs.Glass,
                GenieEffectEnabled = Prefs.Genie,
                Edge = (DockEdge)Prefs.Edge,
                Shortcuts = Prefs.Pins.Select(pin => new DockShortcut(pin.Name, pin.Target)).ToArray()
            });
        }
        // Older releases allowed the two language settings to disagree. Preserve an existing Arabic selection.
        if (Prefs.Arabic && features.Current.Language != AppLanguage.Arabic)
            features.Save(features.Current with { Language = AppLanguage.Arabic });
        UiText.Current.SetLanguage(Prefs.Arabic ? AppLanguage.Arabic : features.Current.Language);
        GlassQuality.Set(features.Current.GlassQuality);
        ThemeManager.AccentFromWallpaper = features.Current.AccentFromWallpaper;
        ThemeManager.MusicTint = features.Current.MusicTint;
        ThemeManager.Apply(AutoTheme.Effective(features.Current), features.Current.SurfaceOpacity, features.Current.Style);
        _sunTheme ??= new SunTheme(features, () => Prefs.PrayerLocation);
        _accentWatcher ??= new WallpaperAccentWatcher(features);
        _hotCorners ??= new HotCornerHost(features);
        _musicTint ??= new MusicTintWatcher(features);
        _lowBattery ??= new LowBatteryWatcher(features);
        DockProfiles ??= new DockProfileHost(features);
        _mcp ??= new Dockhaven.Services.Mcp.McpHost(features);
        features.Changed += (_, _) => SyncBluetoothToast();
        SyncBluetoothToast();
        var dock = new MainWindow(features);
        _featureDock = dock;
        MainWindow = dock;
        dock.Closed += (_, _) =>
        {
            _featureDock = null;
            if (!_exiting) Shortcuts?.Sync(); // the rows that need the full dock are released
            if (!_exiting && Prefs.AdvancedDock)
                Dispatcher.BeginInvoke(() => Change(() => Prefs.AdvancedDock = false));
        };
        dock.Show();
        FeatureLanguageChanged(features, EventArgs.Empty);
        Shortcuts?.Sync(); // and registered when it appears
    }

    internal void Restart(string why, string askedBy)
    {
        _restartRequested = true;
        ExitDock(why, askedBy);
    }

    internal void ExitDock(string why, string askedBy)
    {
        using var busy = UiWatchdog.Doing(UiWork.Exit);
        if (!AppUpdatesWindow.MayQuit(() => GlassDialog.Confirm(Preferences.AppName, UiText.Get("AppUpdatesExitAsk"),
                UiText.Get("AppUpdatesExitYes"), UiText.Get("WifiCancel"))))
        {
            _restartRequested = false;
            return;
        }
        _exiting = true;
        if (_featureDock is { } dock)
        {
            dock.Close();
            if (_featureDock is not null)
            {
                Exits?.StaysOpen(why, askedBy);
                _restartRequested = false;
                _exiting = false;
                return;
            }
        }
        ShutDownFor(why, askedBy, _restartRequested ? "yes, Dockhaven starts itself again" : "no");
    }
}


