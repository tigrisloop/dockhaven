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
    private MusicTintWatcher? _musicTint;
    private CornerWindows? _corners;
    private QuickLookHost? _quickLook;
    private LowBatteryWatcher? _lowBattery;
    private SystemAlertWatcher? _systemAlerts;
    internal DockProfileHost? DockProfiles { get; private set; }
    /// <summary>Look at the sun again (the saved city or the switch changed).</summary>
    internal void RefreshSunTheme() => _sunTheme?.Refresh();
    private bool _exiting;
    private bool _restartRequested;
    internal MainWindow? FeatureDock => _featureDock;
    /// <summary>Is a full-screen app in front? The one question for both docks; a test puts its own answer here.</summary>
    internal Func<bool> FullScreenAppInFront = Services.FullScreen.AppInFront;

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

    /// <summary>
    /// The full dock keeps its own pins. They are taken from settings.json at its first start (<paramref name="first"/>), and once
    /// more for someone who ran the compact dock alone (up to 1.2.0), whose pins would otherwise be gone from sight. True: saved now.
    /// </summary>
    internal static bool MovePins(Preferences prefs, ApplicationPreferences features, bool first, string? primary)
    {
        var compact = prefs.OldAdvancedDock == false;
        if (!first && !compact) return false;
        // What the main display's compact dock showed: its own separate pins and edge, where it had them.
        var own = primary is null ? null : prefs.MonitorDocks.GetValueOrDefault(primary);
        var full = features.Current;
        var have = first ? [] : full.Shortcuts ?? [];
        var next = full with
        {
            Edge = (DockEdge)(own?.Edge ?? prefs.Edge),
            Shortcuts = [.. have, .. (own?.Pins ?? prefs.Pins)
                .Where(pin => !have.Any(s => s.Target.Equals(pin.Target, StringComparison.OrdinalIgnoreCase)))
                .Select(pin => new DockShortcut(pin.Name, pin.Target))]
        };
        if (first || compact) next = next with { LiveDockGlass = prefs.Glass, GenieEffectEnabled = prefs.Genie };
        if (first)
            next = next with { Language = prefs.Arabic ? AppLanguage.Arabic : AppLanguage.English, HideDesktopIcons = false };
        // The compact dock's size: 42 was its default. Its own menu saved a size for one display only.
        var size = own?.Size ?? prefs.Size;
        if (prefs.Size != 42 || size != 42) next = next with { DockScale = Math.Clamp(size / 50d, 0.8, 1.6) };
        // The docks of further displays go on reading settings.json, which has no page any more: a running effect moves to Settings.
        var effect = compact ? EffectsLayer.SaveKinds(EffectsLayer.ReadKinds(prefs.Effects)) : "off";
        if (effect != "off") next = next with { DockEffect = effect };
        // What else the compact dock kept in settings.json and the full dock reads from its own file.
        if (compact)
        {
            next = next with
            {
                AutoHide = MonitorDock.EffectiveAutoHide(own, prefs.AutoHide) ? AutoHideMode.Always : AutoHideMode.Disabled,
                // Its one azan switch. Settings writes its own switch back to these two, so it has to say the same.
                PrayerAzan = prefs.PrayerReminder && prefs.PrayerSound,
                Widgets = next.WidgetOptions with { PrayerCity = prefs.PrayerCity, PrayerCountry = prefs.PrayerCountry }
            };
            if (!prefs.Arabic && next.Language == AppLanguage.Arabic) next = next with { Language = AppLanguage.English };
        }
        if (features.Save(next) is not null) return false; // tried again at the next start
        if (compact) prefs.Effects = "off";
        prefs.OldAdvancedDock = null;
        return true;
    }

    internal void SyncFeatureDock()
    {
        if (_featureDock is not null) return;
        var features = FeaturePreferences;
        var first = CopiesIntoFullDock(Path.Combine(DataDirectory, "feature-settings.json"), Preferences.PathOnDisk);
        if ((first || Prefs.OldAdvancedDock == false)
            && MovePins(Prefs, features, first, Displays.Read().FirstOrDefault(display => display.Primary).Key))
            SaveCompactPreferences();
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
        _musicTint ??= new MusicTintWatcher(features);
        _lowBattery ??= new LowBatteryWatcher(features);
        _systemAlerts ??= new SystemAlertWatcher(features);
        StartSettingsSync(features);
        DockProfiles ??= new DockProfileHost(features);
        StartAutomations(features);
        features.Changed += (_, _) => SyncBluetoothToast();
        SyncBluetoothToast();
        var dock = new MainWindow(features);
        _featureDock = dock;
        MainWindow = dock;
        dock.Closed += (_, _) =>
        {
            _featureDock = null;
            if (_exiting) return;
            Shortcuts?.Sync(); // the rows that need the full dock are released
            QueueDisplays(); // there is no dock without it: it is built again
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


