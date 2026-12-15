using System.IO;
using System.Windows;
using Dockhaven.Files;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    private ApplicationPreferences? _featurePreferences;
    internal static string DataDirectory => Current is App { Smoke: true }
        ? Path.Combine(Path.GetTempPath(), $"Dockhaven-check-{Environment.ProcessId}")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Preferences.AppName);
    private MainWindow? _featureDock;
    private SunTheme? _sunTheme;
    private WallpaperAccentWatcher? _accentWatcher;
    /// <summary>Look at the sun again (the saved city or the switch changed).</summary>
    internal void RefreshSunTheme() => _sunTheme?.Refresh();
    private bool _exiting;
    private bool _restartRequested;
    internal MainWindow? FeatureDock => _featureDock;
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

    internal void ShowFiles(string? path = null) => FilesWindow.Open(path);

    internal void PinFiles(IEnumerable<string> paths)
    {
        if (_featureDock is not null) { _featureDock.PinToDock(paths); return; }
        if (_docks.Values.FirstOrDefault() is { } dock)
            foreach (var path in paths) dock.PinTarget(path);
    }

    internal void PinSearchResult(string path, string title)
    {
        if (_featureDock is not null) _featureDock.PinSearchResult(path, title);
        else _docks.Values.FirstOrDefault()?.PinTarget(path, title);
    }

    private void SyncFeatureDock()
    {
        if (!Prefs.AdvancedDock)
        {
            _featureDock?.Close();
            return;
        }

        if (_featureDock is not null) return;
        var features = FeaturePreferences;
        if (!File.Exists(Path.Combine(DataDirectory, "feature-settings.json")))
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
        ThemeManager.Apply(AutoTheme.Effective(features.Current), features.Current.SurfaceOpacity, features.Current.Style);
        _sunTheme ??= new SunTheme(features, () => Prefs.PrayerLocation);
        _accentWatcher ??= new WallpaperAccentWatcher(features);
        features.Changed += (_, _) => SyncBluetoothToast();
        SyncBluetoothToast();
        var dock = new MainWindow(features);
        _featureDock = dock;
        MainWindow = dock;
        dock.Closed += (_, _) =>
        {
            _featureDock = null;
            if (!_exiting && Prefs.AdvancedDock)
                Dispatcher.BeginInvoke(() => Change(() => Prefs.AdvancedDock = false));
        };
        dock.Show();
        FeatureLanguageChanged(features, EventArgs.Empty);
    }

    public void Restart()
    {
        _restartRequested = true;
        ExitDock();
    }

    internal void ExitDock()
    {
        _exiting = true;
        if (_featureDock is { } dock)
        {
            dock.Close();
            if (_featureDock is not null)
            {
                _restartRequested = false;
                _exiting = false;
                return;
            }
        }
        Shutdown();
    }
}


