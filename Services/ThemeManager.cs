using System.Windows;
using System.Windows.Media;
using Dockhaven.Models;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Services;

public static class ThemeManager
{
    private static ResourceDictionary? _palette;
    private static ResourceDictionary? _style;
    private static string _styleId = ThemeStyles.Glass;
    private static readonly ResourceDictionary Materials = new();
    private static double _opacity = 0.9;

    static ThemeManager() => GlassQuality.Changed += () => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_palette is not null) SetSurfaceOpacity(_opacity);
    });

    /// <summary>The accent comes from the wallpaper (set from the settings before <see cref="Apply"/>).</summary>
    public static bool AccentFromWallpaper { get; set; }

    /// <summary>The accent follows the album art while music plays (set from the settings).</summary>
    public static bool MusicTint { get; set; }

    /// <summary>The album art of the track playing now (BGRA pixels), or null. Written by the music tint watcher.</summary>
    public static (byte[] Pixels, int Width, int Height, string Stamp)? MusicPicture { get; set; }

    private static string _accentKey = "";
    private static Color? _accent;

    /// <summary>The style last applied ("glass", "black"…).</summary>
    public static string CurrentStyle => _styleId;

    /// <summary>The palette last applied (dark or light), after a style's own base has been taken into account.</summary>
    public static AppTheme CurrentTheme { get; private set; } = AppTheme.Dark;

    /// <summary>
    /// Loads the dark or light palette, lays the chosen style over it (a style brings its own base: the light
    /// styles always sit on the light palette) and sets the materials' opacity.
    /// </summary>
    public static void Apply(AppTheme theme, double opacity = 0.9, string? style = null)
    {
        using var busy = UiWatchdog.Doing(UiWork.Theme);
        var look = ThemeStyles.Find(style ?? _styleId);
        if (look.Id != ThemeStyles.Glass) theme = look.Base;
        CurrentTheme = theme;
        GlassQuality.Hook();
        var source = $"/Dockhaven;component/Design/Palettes/{theme}.xaml";
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        if (_palette?.Source?.OriginalString != source)
        {
            var next = new ResourceDictionary { Source = new Uri(source, UriKind.Relative) };
            if (_palette is not null) dictionaries.Remove(_palette);
            dictionaries.Add(next);
            _palette = next;
        }
        if (_style is not null && look.Id != _styleId) dictionaries.Remove(_style);
        if (look.Id != _styleId || (_style is null && look.Id != ThemeStyles.Glass))
        {
            _style = ThemeStyles.Overlay(look);
            _styleId = look.Id;
        }
        // Order: palette, then the style over it, then the opacity-adjusted materials on top.
        dictionaries.Remove(Materials);
        if (_style is not null)
        {
            dictionaries.Remove(_style);
            dictionaries.Add(_style);
        }
        dictionaries.Add(Materials);
        SetSurfaceOpacity(opacity);
    }

    /// <summary>
    /// Writes the wallpaper accent over the palette's, or takes it away. Only with the Glass look (the other looks bring their
    /// own colours), never in Windows high-contrast mode, and only when the picture has a colour that can be read on the surface.
    /// </summary>
    private static void ApplyAccent()
    {
        foreach (var name in new[] { "AccentBrush", "AccentText", "WidgetAccent" }) Materials.Remove(name);
        if (SystemParameters.HighContrast || _styleId != ThemeStyles.Glass || _palette is null) return;
        // Music wins over the wallpaper only while a track plays; the wallpaper accent is the second choice.
        var music = MusicTint ? MusicPicture : null;
        if (music is null && !AccentFromWallpaper) return;
        if ((music ?? WallpaperTint.Snapshot()) is not { } picture) return;
        var surface = ((SolidColorBrush)_palette["SurfacePopup"]).Color;
        var stamp = (music is null ? "wallpaper|" : "music|") + picture.Stamp + "|" + CurrentTheme;
        if (stamp != _accentKey)
        {
            _accent = WallpaperAccent.Choose(picture.Pixels, picture.Width, picture.Height, surface);
            _accentKey = stamp;
        }
        if (_accent is not { } accent) return;
        SolidColorBrush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }
        Materials["AccentBrush"] = Frozen(accent);
        Materials["AccentText"] = Frozen(WallpaperAccent.OnAccent(accent));
        Materials["WidgetAccent"] = Frozen(accent);
    }

    /// <summary>The dock and menu materials were made again (another theme, style or opacity).</summary>
    public static event EventHandler? MaterialsChanged;

    public static void SetSurfaceOpacity(double opacity)
    {
        if (!double.IsFinite(opacity) || opacity is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(opacity));
        if (_palette is null) throw new InvalidOperationException("The theme must be initialized before its materials.");
        _opacity = opacity;
        var alpha = (byte)Math.Round(opacity * 255);
        var level = GlassQuality.Effective;
        var dense = GlassQuality.DenseAlpha(CurrentTheme, level);
        GlassQuality.WriteTo(Materials, CurrentTheme, level, opacity);
        var settings = ((SolidColorBrush)_palette["SettingsBackground"]).Color;
        // Glass style (dark): the window wears the same grey frost as the dock and the cards, not a flat palette colour.
        if (_styleId == ThemeStyles.Glass) settings = GlassQuality.Tint(CurrentTheme);
        settings.A = Math.Max(alpha, dense); // text surfaces stay readable even at 0%, over any wallpaper (4.5:1)
        var settingsBrush = new SolidColorBrush(settings);
        settingsBrush.Freeze();
        Materials["SettingsGlassMaterial"] = settingsBrush;
        foreach (var key in new[] { "DockMaterial", "MenuMaterial" })
        {
            var from = _style is not null && _style.Contains(key) ? _style[key] : _palette[key];
            var material = ((LinearGradientBrush)from).Clone();
            foreach (var stop in material.GradientStops)
            {
                var color = stop.Color;
                // Menus are frosted, not see-through: whatever is behind them must never read through the text.
                color.A = key == "MenuMaterial" ? Math.Max(alpha, GlassQuality.MenuAlpha(CurrentTheme, level)) : GlassQuality.DockAlpha(level, alpha);
                stop.Color = color;
            }
            material.Freeze();
            Materials[key] = material;
        }
        ApplyAccent();
        // Popups and the frosted side panels carry text: their tint never gets thinner than the dense tint of the level.
        var popupFloor = level == GlassLevel.Solid ? (byte)0xFF : Math.Max(dense, (byte)0xF0);
        var popup = ((LinearGradientBrush)(_style is not null && _style.Contains("WidgetPopupFill") ? _style["WidgetPopupFill"] : _palette["WidgetPopupFill"])).Clone();
        foreach (var stop in popup.GradientStops) { var color = stop.Color; color.A = Math.Max(color.A, popupFloor); stop.Color = color; }
        popup.Freeze();
        Materials["WidgetPopupFill"] = popup;
        var frost = (Color)(_style is not null && _style.Contains("PanelFrostTint") ? _style["PanelFrostTint"] : _palette["PanelFrostTint"]);
        frost.A = Math.Max(frost.A, dense);
        Materials["PanelFrostTint"] = frost;
        MaterialsChanged?.Invoke(null, EventArgs.Empty);
    }
}
