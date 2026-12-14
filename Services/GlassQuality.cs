using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Dockhaven.Models;

namespace Dockhaven.Services;

/// <summary>Full glass (live blur and a thin tint), Frosted (steady frost, denser tint) and Solid (no see-through at all).</summary>
public enum GlassLevel { Full = 0, Frosted = 1, Solid = 2 }

/// <summary>
/// One setting (<c>GlassQuality</c>, 0 Full, 1 Frosted, 2 Solid) for how see-through every surface is. The setting is a wish:
/// <see cref="Effective"/> drops to Solid when Windows transparency is off, high contrast or the battery saver is on, or a
/// screen capture just failed. The shared surface values (tint, border, shadow, corner radius, opacity) are written into
/// the named resources of Design/Theme.xaml by <see cref="WriteTo"/>, so every surface that uses them follows at once.
/// The alphas are chosen so text keeps 4.5:1 against its surface over the worst backdrop (a white page or a black desktop).
/// </summary>
internal static class GlassQuality
{
    private static bool _hooked, _transparency = true, _captureFailed;
    private static long _failedAt;
    private static int _setting;

    internal static event Action? Changed;

    /// <summary>The saved choice, 0 to 2.</summary>
    internal static int Setting => _setting;

    internal static bool CaptureFailed => _captureFailed;

    /// <summary>What really applies now, after Windows transparency, high contrast, battery saver and capture failures.</summary>
    internal static GlassLevel Effective => Resolve(_setting, _transparency, SystemParameters.HighContrast, PowerSaver.Active, _captureFailed);

    internal static GlassLevel Resolve(int setting, bool transparencyOn, bool highContrast, bool batterySaver, bool captureFailed)
    {
        if (!transparencyOn || highContrast || batterySaver || captureFailed) return GlassLevel.Solid;
        return Enum.IsDefined((GlassLevel)setting) ? (GlassLevel)setting : GlassLevel.Full;
    }

    internal static void Set(int setting)
    {
        setting = Math.Clamp(setting, 0, 2);
        if (_setting == setting) return;
        _setting = setting;
        Changed?.Invoke();
    }

    /// <summary>A screen capture for glass worked or failed. A failure makes every surface solid until the next one works.</summary>
    internal static void NoteCapture(bool worked)
    {
        if (!worked) _failedAt = Environment.TickCount64;
        else if (Environment.TickCount64 - _failedAt < 5000) return; // an on-off flicker would redraw every surface each time
        if (_captureFailed == !worked) return;
        _captureFailed = !worked;
        Changed?.Invoke();
    }

    /// <summary>Starts watching the Windows settings that switch glass off. Call once, on the UI thread.</summary>
    internal static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        var dispatcher = Application.Current?.Dispatcher;
        _transparency = ReadTransparency();
        void Recheck()
        {
            var now = ReadTransparency();
            if (now != _transparency) { _transparency = now; Changed?.Invoke(); }
        }
        SystemEvents.UserPreferenceChanged += (_, _) => dispatcher?.BeginInvoke(Recheck);
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast)) dispatcher?.BeginInvoke(() => Changed?.Invoke());
        };
        PowerSaver.Changed += () => dispatcher?.BeginInvoke(() => Changed?.Invoke());
    }

    private static bool ReadTransparency()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int value || value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { return true; }
    }

    // ---- values (pure: the tests read these) ----

    /// <summary>The tint colour of dense-text surfaces (Settings, panels, popups); a very dark grey or a very light grey.</summary>
    internal static Color Tint(AppTheme theme) => theme == AppTheme.Dark ? Color.FromRgb(0x15, 0x16, 0x1A) : Color.FromRgb(0xF7, 0xF8, 0xFA);

    /// <summary>How opaque the tint is under dense text. Full = the thinnest tint that still keeps 4.5:1 over the worst backdrop.</summary>
    internal static byte DenseAlpha(AppTheme theme, GlassLevel level) => (theme, level) switch
    {
        (_, GlassLevel.Solid) => 0xFF,
        (AppTheme.Dark, GlassLevel.Full) => 0xCC,
        (AppTheme.Dark, _) => 0xE6,
        (_, GlassLevel.Full) => 0xF0,
        _ => 0xF6
    };

    /// <summary>Menus: never thinner than the old 0xE0, and never thinner than the dense tint.</summary>
    internal static byte MenuAlpha(AppTheme theme, GlassLevel level) => Math.Max(DenseAlpha(theme, level), (byte)(level == GlassLevel.Solid ? 0xFF : 0xE0));

    /// <summary>The dock and top bar carry icons, not text, so they follow the user's opacity (a floor for Frosted, solid for Solid).</summary>
    internal static byte DockAlpha(GlassLevel level, byte userAlpha) => level switch
    {
        GlassLevel.Solid => 0xFF,
        GlassLevel.Frosted => Math.Max(userAlpha, (byte)0xC8),
        _ => userAlpha
    };

    /// <summary>The thin line around a surface. White on dark, black on light, firmer when there is no blur to separate it.</summary>
    internal static Color Border(AppTheme theme, GlassLevel level)
    {
        var alpha = level switch { GlassLevel.Full => (byte)0x30, GlassLevel.Frosted => (byte)0x3C, _ => (byte)0x55 };
        return theme == AppTheme.Dark ? Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF) : Color.FromArgb((byte)(alpha - 0x10), 0, 0, 0);
    }

    internal static Color Shadow(GlassLevel level) => Color.FromArgb(level == GlassLevel.Solid ? (byte)0x80 : (byte)0x66, 0, 0, 0);

    internal static CornerRadius Radius(GlassLevel level) => new(level == GlassLevel.Solid ? 8 : 12);

    /// <summary>The colour of <paramref name="top"/> (with its own alpha) laid over an opaque <paramref name="backdrop"/>.</summary>
    internal static Color Over(Color top, Color backdrop)
    {
        var a = top.A / 255.0;
        byte Mix(byte t, byte b) => (byte)Math.Round(t * a + b * (1 - a));
        return Color.FromRgb(Mix(top.R, backdrop.R), Mix(top.G, backdrop.G), Mix(top.B, backdrop.B));
    }

    internal static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            var s = value / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    /// <summary>WCAG contrast ratio, 1 to 21.</summary>
    internal static double Contrast(Color a, Color b)
    {
        var (high, low) = (Math.Max(Luminance(a), Luminance(b)), Math.Min(Luminance(a), Luminance(b)));
        return (high + 0.05) / (low + 0.05);
    }

    /// <summary>Writes the shared surface values into <paramref name="resources"/> (the dictionary that sits on top of the palette).</summary>
    internal static void WriteTo(ResourceDictionary resources, AppTheme theme, GlassLevel level, double opacity)
    {
        var tint = Tint(theme);
        tint.A = DenseAlpha(theme, level);
        var brush = new SolidColorBrush(tint);
        brush.Freeze();
        var border = new SolidColorBrush(Border(theme, level));
        border.Freeze();
        resources["SurfaceTint"] = tint;
        resources["SurfaceTintBrush"] = brush;
        resources["SurfaceBorderBrush"] = border;
        resources["SurfaceShadowColor"] = Shadow(level);
        resources["SurfaceCornerRadius"] = Radius(level);
        resources["SurfaceTintOpacity"] = tint.A / 255.0;
        resources["SurfaceLevel"] = (int)level;
    }
}
