using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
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

    private static readonly ConditionalWeakTable<BitmapSource, BitmapSource> Framed = new();

    /// <summary>
    /// A program the pack has no picture for still gets the macOS look: its own icon on a rounded light tile with a soft shadow
    /// (an icon that already fills a square is cut to the rounded shape). Pack off: the icon as it is.
    /// </summary>
    internal static BitmapSource? Frame(BitmapSource? icon)
    {
        if (!Enabled || icon is null) return icon;
        if (Framed.TryGetValue(icon, out var done)) return done;
        BitmapSource result;
        try { result = Draw(icon); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException) { result = icon; }
        Framed.AddOrUpdate(icon, result);
        return result;
    }

    /// <summary>True when the four corners of the picture are solid: the icon is a full square, not a shape on transparency (pure, tested).</summary>
    internal static bool FillsTheSquare(byte[] bgra, int width, int height)
    {
        if (width < 8 || height < 8 || bgra.Length < width * height * 4) return false;
        bool Solid(int x, int y) => bgra[(y * width + x) * 4 + 3] >= 230;
        return Solid(1, 1) && Solid(width - 2, 1) && Solid(1, height - 2) && Solid(width - 2, height - 2);
    }

    private static BitmapSource Draw(BitmapSource icon)
    {
        const int size = 128;
        var converted = new FormatConvertedBitmap(icon, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
        var full = FillsTheSquare(pixels, converted.PixelWidth, converted.PixelHeight);
        var tile = new Rect(8, 6, 112, 112);
        var shape = new RectangleGeometry(tile, 26, 26);
        shape.Freeze();
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (full)
            {
                dc.PushClip(shape);
                dc.DrawImage(icon, tile);
                dc.Pop();
            }
            else
            {
                var fill = new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xE4, 0xE5, 0xEB), 90);
                fill.Freeze();
                var rim = new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), 1);
                rim.Freeze();
                dc.DrawGeometry(fill, rim, shape);
                var inner = new Rect(tile.X + 20, tile.Y + 20, tile.Width - 40, tile.Height - 40);
                dc.DrawImage(icon, inner);
            }
        }
        // The shadow lives on a second visual under the tile, so the icon itself stays sharp.
        var shadow = new DrawingVisual { Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 8, ShadowDepth = 2, Direction = 270, Opacity = 0.35, RenderingBias = RenderingBias.Performance } };
        using (var dc = shadow.RenderOpen()) dc.DrawGeometry(Brushes.Black, null, new RectangleGeometry(new Rect(tile.X + 1, tile.Y + 1, tile.Width - 2, tile.Height - 2), 26, 26));
        var both = new ContainerVisual();
        both.Children.Add(shadow);
        both.Children.Add(visual);
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(both);
        bitmap.Freeze();
        return bitmap;
    }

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
