using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>
/// The built-in "macOS Big Sur" icon pack: well-known programs get the rounded-square macOS look on the dock. On by default;
/// Settings can turn it off (programs then show their own icon). A custom icon the user chose always wins. A program the
/// pack does not know keeps its own icon. The pictures are in Assets/IconPacks/BigSur (see THIRD_PARTY_NOTICES.md).
/// </summary>
internal static class MacIconPack
{
    /// <summary>Set from the settings; the pack is the default.</summary>
    internal static bool Enabled { get; set; } = true;

    /// <summary>Program file name (no .exe, lower case) to the picture's name.</summary>
    private static readonly Dictionary<string, string> ByProgram = new(StringComparer.OrdinalIgnoreCase)
    {
        ["brave"] = "brave", ["chrome"] = "chrome", ["msedge"] = "edge", ["firefox"] = "firefox", ["yandex"] = "yandex",
        ["whatsapp"] = "whatsapp", ["whatsapp.root"] = "whatsapp", ["telegram"] = "telegram", ["discord"] = "discord",
        ["spotify"] = "spotify", ["vlc"] = "vlc", ["obs64"] = "obs", ["obs32"] = "obs",
        ["code"] = "vscode", ["devenv"] = "visualstudio", ["pycharm64"] = "pycharm", ["idea64"] = "intellij", ["studio64"] = "androidstudio",
        ["winword"] = "word", ["excel"] = "excel", ["powerpnt"] = "powerpoint", ["outlook"] = "outlook", ["onenote"] = "onenote",
        ["ms-teams"] = "teams", ["teams"] = "teams", ["onedrive"] = "onedrive",
        ["notion"] = "notion", ["figma"] = "figma", ["zoom"] = "zoom", ["steam"] = "steam", ["epicgameslauncher"] = "epicgames",
        ["photoshop"] = "photoshop", ["illustrator"] = "illustrator", ["adobe premiere pro"] = "premiere", ["afterfx"] = "aftereffects",
        ["lightroom"] = "lightroom", ["indesign"] = "indesign", ["blender"] = "blender", ["resolve"] = "resolve",
        ["minecraftlauncher"] = "minecraft", ["robloxplayerbeta"] = "roblox", ["roblox"] = "roblox",
        ["explorer"] = "finder", ["calc"] = "calculator", ["calculatorapp"] = "calculator", ["notepad"] = "notes",
        ["mysqlworkbench"] = "mysqlworkbench", ["calibre"] = "calibre", ["bluestacks"] = "bluestacks"
    };

    private static readonly Dictionary<string, BitmapSource?> Loaded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The picture's name for a program path, or null when the pack has none (pure, tested).</summary>
    internal static string? KeyFor(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 1024) return null;
        var name = Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/'));
        return Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) && ByProgram.TryGetValue(name, out var key) ? key : null;
    }

    /// <summary>Every picture name the table points at (a test checks that each file exists).</summary>
    internal static IEnumerable<string> Keys => ByProgram.Values.Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>The pack's picture for this program, or null (pack off, program not in the pack).</summary>
    internal static BitmapSource? Find(string? path)
    {
        if (!Enabled || KeyFor(path) is not { } key) return null;
        if (Loaded.TryGetValue(key, out var cached)) return cached;
        BitmapSource? image = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 128;
            bitmap.UriSource = new Uri($"pack://application:,,,/Assets/IconPacks/BigSur/{key}.png", UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        catch (Exception ex) when (ex is IOException or UriFormatException or NotSupportedException or FileFormatException or InvalidOperationException)
        {
            AppLog.Write($"Icon pack: {key}: {ex.Message}");
        }
        Loaded[key] = image;
        return image;
    }
}
