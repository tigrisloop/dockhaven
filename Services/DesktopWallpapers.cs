using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace Dockhaven.Services;

/// <summary>What a wallpaper file is: a video (the original kind), a still picture, or one of Dockhaven's built-in animated scenes.</summary>
public enum WallpaperKind { Video, Image, Scene }

internal static class WallpaperKinds
{
    internal const string ScenePrefix = "dockhaven-scene:";
    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp", ".webp", ".gif" };

    internal static WallpaperKind Of(string? path) =>
        path is not null && path.StartsWith(ScenePrefix, StringComparison.Ordinal) ? WallpaperKind.Scene
        : path is not null && Images.Contains(Path.GetExtension(path)) ? WallpaperKind.Image
        : WallpaperKind.Video;

    internal static string? SceneId(string? path) => Of(path) == WallpaperKind.Scene ? path![ScenePrefix.Length..] : null;
}

/// <summary>
/// A different wallpaper on each Windows virtual desktop: the map is desktop id (32 hex digits) to a video, a picture or a built-in
/// scene. A desktop with no entry follows the normal wallpaper rules (the library, the main switch).
/// </summary>
internal static class DesktopWallpapers
{
    internal const int MaxDesktops = 20;
    private static readonly Regex Id = new("^[0-9a-f]{32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static string? For(IReadOnlyDictionary<string, string>? map, string? desktop) =>
        desktop is not null && map is not null && map.TryGetValue(desktop, out var path) ? path : null;

    internal static IReadOnlyDictionary<string, string>? With(IReadOnlyDictionary<string, string>? map, string desktop, string? path)
    {
        var copy = new Dictionary<string, string>(map ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(path)) copy.Remove(desktop);
        else copy[desktop] = path;
        return copy.Count == 0 ? null : copy;
    }

    /// <summary>A settings file may only bring ids, plain file paths (or a built-in scene id) and at most <see cref="MaxDesktops"/> entries.</summary>
    internal static IReadOnlyDictionary<string, string>? Clean(IReadOnlyDictionary<string, string>? map)
    {
        if (map is null) return null;
        var clean = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (desktop, path) in map)
        {
            if (clean.Count >= MaxDesktops) break;
            if (desktop is null || !Id.IsMatch(desktop) || string.IsNullOrWhiteSpace(path) || path.Length > 260 || path.Any(char.IsControl)) continue;
            var kind = WallpaperKinds.Of(path);
            if (kind == WallpaperKind.Scene || !Path.IsPathFullyQualified(path)) continue;
            clean[desktop] = path;
        }
        return clean.Count == 0 ? null : clean;
    }
}

/// <summary>
/// Chooses what plays now: the current virtual desktop's own wallpaper when it has one, otherwise the normal setting. It looks at the
/// desktop once a second (Windows has no event for a desktop change that works on both Windows 10 and 11) and only touches the
/// wallpaper when the desktop actually changed.
/// </summary>
internal static class DesktopWallpaper
{
    private static DispatcherTimer? _timer;
    private static Func<Models.DockSettings>? _settings;
    private static string? _desktop;

    /// <summary>The wallpaper to use for these settings on this desktop, or null for the normal rules.</summary>
    internal static string? Choice(Models.DockSettings settings, string? desktop, Func<string, bool>? exists = null)
    {
        var path = DesktopWallpapers.For(settings.DesktopWallpapers, desktop);
        if (path is null || WallpaperKinds.Of(path) == WallpaperKind.Scene) return null;
        exists ??= File.Exists;
        return exists(path) ? path : null;   // a file that is gone falls back to the normal wallpaper
    }

    /// <summary>Applies the wallpaper for the current desktop (called when settings change, and when the desktop does).</summary>
    internal static void Apply(Models.DockSettings settings)
    {
        _settings ??= () => settings;
        var forced = Choice(settings, _desktop = VirtualDesktops.CurrentId());
        LiveWallpaper.Override = forced;
        LiveWallpaper.Apply(forced is not null || settings.LiveWallpaper, forced ?? settings.LiveWallpaperPath);
        Watch(settings);
    }

    /// <summary>The desktop is only watched while there is something to switch between: some desktop has its own wallpaper.</summary>
    private static void Watch(Models.DockSettings settings)
    {
        if (_timer is not null) _timer.IsEnabled = settings.DesktopWallpapers is { Count: > 0 } || LiveWallpaper.Override is not null;
    }

    internal static void Start(Func<Models.DockSettings> settings)
    {
        _settings = settings;
        if (_timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            var now = VirtualDesktops.CurrentId();
            if (now == _desktop || now is null) return;
            Apply(_settings!());
        };
        Watch(settings());
    }

    internal static void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }
}
