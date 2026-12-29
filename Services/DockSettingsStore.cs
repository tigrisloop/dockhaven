using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dockhaven.Models;

namespace Dockhaven.Services;

public sealed class DockSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private readonly string _path;

    public DockSettingsStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Dockhaven.App.DataDirectory,
            "feature-settings.json");
    }

    /// <summary>What is used when the file cannot be read: lyrics off and not asked (they send song names out, so they never start by accident).</summary>
    private static DockSettings SafeDefaults => new() { ShowLyrics = false, LyricsAsked = false };

    public (DockSettings Settings, string? Error) Load()
    {
        if (!File.Exists(_path))
        {
            // A new install: lyrics start off and are asked about once (they send the song's title and artist to LRCLIB).
            return (SafeDefaults, null);
        }

        try
        {
            if (Parse(File.ReadAllText(_path)) is { } settings) return (settings, null);
            UnreadableFile.Keep(_path);
            return (SafeDefaults, "Dock ayarları geçersiz. Dosyayı düzeltin veya silip uygulamayı yeniden başlatın.");
        }
        catch (JsonException)
        {
            UnreadableFile.Keep(_path);
            return (SafeDefaults, "Dock ayarları okunamadı. JSON biçimini düzeltin veya dosyayı silip yeniden başlatın.");
        }
        catch (IOException ex)
        {
            UnreadableFile.Keep(_path, ex);
            return (SafeDefaults, "Dock ayarları diskten okunamadı.");
        }
        catch (UnauthorizedAccessException ex)
        {
            UnreadableFile.Keep(_path, ex);
            return (SafeDefaults, "Dock ayarlarına erişim izni yok.");
        }
    }

    /// <summary>The settings a file's text holds, every value in its range, or null when they are not usable. Throws on what is not JSON of that shape.</summary>
    internal static DockSettings? Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<DockSettings>(json, JsonOptions);
        if (settings is null || !IsValid(settings)) return null;

        // A hand-edited or newer file with a number out of range falls back to the default instead of failing the whole file.
        settings = settings with
        {
            GlassQuality = settings.GlassQuality is >= 0 and <= 2 ? settings.GlassQuality : 0,
            PlayerLook = PlayerLooks.Clean(settings.PlayerLook),
            OpenAnimation = WindowEffects.Clean(settings.OpenAnimation),
            CloseAnimationStyle = WindowEffects.Clean(settings.CloseAnimationStyle),
            // A shared or hand-edited file may only bring in web addresses with one {q}; anything else is dropped.
            WebKeywords = settings.WebKeywords is null ? null : WebSearchKeywords.Clean(settings.WebKeywords),
            Widgets = CleanWidgets(settings.Widgets),
            CustomThemes = ThemeFile.CleanList(settings.CustomThemes),
            FolderStacks = Services.FolderStacks.Clean(settings.FolderStacks),
            AppGroups = Groups.Clean(settings.AppGroups),
            Workspaces = Services.Workspaces.Clean(settings.Workspaces),
            EnabledPlugins = Services.Plugins.CleanApprovals(settings.EnabledPlugins),
            DesktopWallpapers = Services.DesktopWallpapers.Clean(settings.DesktopWallpapers),
            ControlCenterLayout = Services.ControlCenterLayout.Clean(settings.ControlCenterLayout),
            Hotkeys = settings.Hotkeys?.Clean(),
            ShortcutSheet = settings.ShortcutSheet?.Clean(),
            NumberKeys = settings.NumberKeys?.Clean(),
            Mars = settings.Mars?.Clean(),
            WindowCommands = settings.WindowCommands?.Clean(),
            DesktopReveal = settings.DesktopReveal?.Clean(),
            SlideBack = settings.SlideBack?.Clean(),
            AppNap = settings.AppNap?.Clean(),
            Tiling = settings.Tiling?.Clean(),
            DisplayRestore = settings.DisplayRestore?.Clean(),
            WindowTabs = settings.WindowTabs?.Clean(),
            Pip = settings.Pip?.Clean(),
            FileSearch = settings.FileSearch?.Clean(),
            Snippets = settings.Snippets?.Clean(),
            QuickSearchShelf = settings.QuickSearchShelf?.Clean(),
            UsageRanking = settings.UsageRanking?.Clean(),
            MouseTools = settings.MouseTools?.Clean(),
            QuickLook = settings.QuickLook?.Clean(),
            Capture = settings.Capture?.Clean(),
            Recording = settings.Recording?.Clean(),
            CaptureHistory = settings.CaptureHistory?.Clean(),
            Presenter = settings.Presenter?.Clean(),
            AppUpdates = settings.AppUpdates?.Clean(),
            Automations = settings.Automations?.Clean(),
            ScreenTime = settings.ScreenTime?.Clean(),
            DeskShelves = settings.DeskShelves?.Clean(),
            ScreenCorners = settings.ScreenCorners?.Clean(),
            AttentionBounce = settings.AttentionBounce?.Clean(),
            PanelMode = settings.PanelMode?.Clean(),
            Calls = settings.Calls?.Clean(),
            Visualizer = settings.Visualizer?.Clean(),
            SystemMonitor = settings.SystemMonitor?.Clean(),
            LiveActivities = settings.LiveActivities?.Clean(),
            FocusGuard = settings.FocusGuard?.Clean(),
            SettingsSync = settings.SettingsSync?.Clean(),
            WhatsNew = settings.WhatsNew?.Clean(),
            QuickNote = settings.QuickNote?.Clean(),
            ThemeGallery = settings.ThemeGallery?.Clean()
        };
        return settings;
    }

    public string? Save(DockSettings settings)
    {
        if (!IsValid(settings))
            return "Ayar değerleri geçersiz.";
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (directory is null)
            {
                return "Dock ayarları için kayıt yolu oluşturulamadı.";
            }

            if (UnreadableFile.Holds(_path)) return "Dock ayarları diskten okunamadı.";
            if (RestoredFiles.Keeps(_path)) return null;
            Directory.CreateDirectory(directory);
            var temporaryPath = _path + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temporaryPath, _path, overwrite: true);
            return null;
        }
        catch (IOException)
        {
            return "Dock ayarları diske kaydedilemedi.";
        }
        catch (UnauthorizedAccessException)
        {
            return "Dock ayarlarına yazma izni yok.";
        }
    }

    /// <summary>A null prayer city or country in the file would crash the prayer reminder at startup; fall back to the defaults.</summary>
    internal static WidgetSettings? CleanWidgets(WidgetSettings? widgets) => widgets is null ? null : widgets with
    {
        PrayerCity = string.IsNullOrWhiteSpace(widgets.PrayerCity) ? WidgetSettings.Default.PrayerCity : widgets.PrayerCity.Trim(),
        PrayerCountry = widgets.PrayerCountry?.Trim() ?? ""
    };

    private static bool IsValid(DockSettings settings) => Enum.IsDefined(settings.Position)
        && Enum.IsDefined(settings.Theme) && Enum.IsDefined(settings.Language)
        && Enum.IsDefined(settings.AutoHide)
        && double.IsFinite(settings.SurfaceOpacity) && settings.SurfaceOpacity is >= 0 and <= 1
        && settings.PinOrder?.Any(string.IsNullOrWhiteSpace) != true
        && settings.PinOrder?.Distinct(StringComparer.OrdinalIgnoreCase).Count() == settings.PinOrder?.Count;

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
