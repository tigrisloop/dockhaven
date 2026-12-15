using System.Windows.Media;
using Microsoft.Win32;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>
/// An accent colour taken from the wallpaper, adjusted until it can be read on the app's surface (contrast of at least 4.5:1,
/// WCAG AA for text), with a text colour for use on it that also passes. Nothing is changed when the picture has no colour
/// of its own (a grey or plain wallpaper): the normal accent stays.
/// </summary>
internal static class WallpaperAccent
{
    internal const double MinContrast = 4.5;

    /// <summary>The accent for a picture (BGRA pixels) on a surface, or null when the picture has no usable colour.</summary>
    internal static Color? Choose(byte[] bgra, int width, int height, Color surface)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4) return null;
        // Colourful, not-too-dark, not-too-bright pixels decide the hue; hue is averaged as an angle so red 350° and 10° do not give green.
        double sin = 0, cos = 0, saturationSum = 0, weightSum = 0;
        for (var i = 0; i + 3 < width * height * 4; i += 4)
        {
            double b = bgra[i] / 255.0, g = bgra[i + 1] / 255.0, r = bgra[i + 2] / 255.0;
            var (h, s, l) = Hsl(r, g, b);
            if (bgra[i + 3] < 128 || s < 0.15 || l < 0.12 || l > 0.9) continue;
            var weight = s * s * (1 - Math.Abs(l - 0.5));
            sin += Math.Sin(h * 2 * Math.PI) * weight;
            cos += Math.Cos(h * 2 * Math.PI) * weight;
            saturationSum += s * weight;
            weightSum += weight;
        }
        // Less than about 1% of the picture is colourful: it is a grey or plain wallpaper.
        if (weightSum < 0.01 * width * height * 0.05) return null;
        var hue = Math.Atan2(sin, cos) / (2 * Math.PI);
        if (hue < 0) hue += 1;
        var saturation = Math.Clamp(saturationSum / weightSum, 0.45, 0.85);
        var lightSurface = GlassQuality.Luminance(surface) > 0.4;
        // Start from a pleasant lightness and move away from the surface until the contrast is enough.
        var lightness = lightSurface ? 0.40 : 0.70;
        for (var step = 0; step < 60; step++)
        {
            var accent = FromHsl(hue, saturation, lightness);
            if (GlassQuality.Contrast(accent, surface) >= MinContrast) return accent;
            lightness += lightSurface ? -0.01 : 0.01;
            if (lightness is < 0.05 or > 0.95) break;
        }
        return null;
    }

    /// <summary>Black or white, whichever reads better on the accent (never under 4.5:1).</summary>
    internal static Color OnAccent(Color accent) =>
        GlassQuality.Contrast(Colors.White, accent) >= GlassQuality.Contrast(Colors.Black, accent) ? Colors.White : Colors.Black;

    internal static (double H, double S, double L) Hsl(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max - min < 1e-9) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h / 6, s, l);
    }

    internal static Color FromHsl(double h, double s, double l)
    {
        double Channel(double t)
        {
            var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var p = 2 * l - q;
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return s <= 0 ? Color.FromRgb(B(l), B(l), B(l)) : Color.FromRgb(B(Channel(h + 1.0 / 3)), B(Channel(h)), B(Channel(h - 1.0 / 3)));
    }
}

/// <summary>Looks at the accent again when Windows changes the wallpaper (a picture, a slideshow step, a theme).</summary>
internal sealed class WallpaperAccentWatcher : IDisposable
{
    private readonly ApplicationPreferences _preferences;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromSeconds(2) };

    public WallpaperAccentWatcher(ApplicationPreferences preferences)
    {
        _preferences = preferences;
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            if (_preferences.Current.AccentFromWallpaper) _preferences.Reapply();
        };
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    private void OnPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.Desktop or UserPreferenceCategory.VisualStyle)) return;
        _debounce.Dispatcher.BeginInvoke(() => { if (_preferences.Current.AccentFromWallpaper) { _debounce.Stop(); _debounce.Start(); } });
    }

    public void Dispose()
    {
        _debounce.Stop();
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
    }
}
