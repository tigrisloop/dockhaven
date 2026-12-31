using System.Collections.Concurrent;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Dockhaven.Models;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>
/// The built-in "macOS" icon packs: well-known programs get a macOS-style rounded-square icon on the dock (the
/// GoldenGate pack, with the older Big Sur pictures as a fallback for programs GoldenGate does not cover). On by
/// default; Settings can turn it off (programs then show their own icon). A custom icon the user chose always wins.
/// A program the packs do not know keeps its own icon. The pictures are in Assets/IconPacks/GoldenGate and
/// Assets/IconPacks/BigSur (see THIRD_PARTY_NOTICES.md).
/// </summary>
internal static class MacIconPack
{
    /// <summary>Set from the settings; the pack is the default.</summary>
    internal static bool Enabled { get; set; } = true;

    /// <summary>The size every caller gets unless it asks for another (the dock's and Start menu's own default).</summary>
    internal const int DefaultPixels = 128;
    private static readonly int[] ThemeSizes = [16, 24, 32, 48, 64, 96, 128, 160, 192, 256, 320, 384];

    /// <summary>Program file name (no .exe, lower case) to the picture's name.</summary>
    private static readonly Dictionary<string, string> ByProgram = new(StringComparer.OrdinalIgnoreCase)
    {
        // GoldenGate keys (preferred when the pack has a picture for the program).
        ["7zfm"] = "archive", ["blender"] = "blender", ["brave"] = "brave", ["calc"] = "calculator",
        ["calculatorapp"] = "calculator", ["calculator"] = "calculator", ["capcut"] = "capcut", ["chess"] = "chess",
        ["chrome"] = "chrome", ["chromium"] = "chrome", ["claude"] = "claude", ["cmake"] = "cmake",
        ["cmake-gui"] = "cmake", ["crossover"] = "crossover", ["discord"] = "discord", ["discordptb"] = "discord",
        ["discordcanary"] = "discord", ["figma"] = "figma", ["explorer"] = "finder", ["firefox"] = "firefox",
        ["flameshot"] = "flameshot", ["heroic"] = "heroic", ["inkscape"] = "inkscape", ["kate"] = "kate",
        ["kdenlive"] = "kdenlive", ["krita"] = "krita", ["minecraftlauncher"] = "minecraft", ["minecraft"] = "minecraft",
        ["minecraft.windows"] = "minecraft", ["modrinth app"] = "modrinth", ["mpv"] = "mpv", ["notepad"] = "notes",
        ["obs64"] = "obs", ["obs32"] = "obs", ["obs"] = "obs", ["obsidian"] = "obsidian", ["osu!"] = "osu",
        ["microsoft.photos"] = "photos", ["photos"] = "photos", ["prismlauncher"] = "prism", ["protonvpn"] = "protonvpn",
        ["qbittorrent"] = "qbittorrent", ["soundrecorder"] = "recorder", ["retroarch"] = "retroarch",
        ["robloxplayerbeta"] = "roblox", ["roblox"] = "roblox", ["robloxplayerlauncher"] = "roblox", ["robloxstudio"] = "roblox",
        ["systemsettings"] = "settings", ["snippingtool"] = "snippingtool", ["smplayer"] = "smplayer",
        ["spotify"] = "spotify", ["steam"] = "steam", ["winstore.app"] = "store", ["taskmgr"] = "taskmanager",
        ["telegram"] = "telegram", ["windowsterminal"] = "terminal", ["wt"] = "terminal", ["virtualbox"] = "virtualbox",
        ["virtualboxvm"] = "virtualbox", ["code"] = "vscode", ["zoom"] = "zoom",

        // Programs only the older Big Sur pictures cover.
        ["msedge"] = "edge", ["yandex"] = "yandex", ["whatsapp"] = "whatsapp", ["whatsapp.root"] = "whatsapp",
        ["vlc"] = "vlc", ["devenv"] = "visualstudio", ["pycharm64"] = "pycharm", ["idea64"] = "intellij",
        ["studio64"] = "androidstudio", ["winword"] = "word", ["excel"] = "excel", ["powerpnt"] = "powerpoint",
        ["outlook"] = "outlook", ["onenote"] = "onenote", ["ms-teams"] = "teams", ["teams"] = "teams",
        ["onedrive"] = "onedrive", ["notion"] = "notion", ["epicgameslauncher"] = "epicgames",
        ["photoshop"] = "photoshop", ["illustrator"] = "illustrator", ["adobe premiere pro"] = "premiere",
        ["afterfx"] = "aftereffects", ["lightroom"] = "lightroom", ["indesign"] = "indesign", ["resolve"] = "resolve",
        ["mysqlworkbench"] = "mysqlworkbench", ["calibre"] = "calibre", ["bluestacks"] = "bluestacks"
    };

    /// <summary>Windows app ids (AppsFolder) whose program file has no fixed path (Store apps, PWAs).</summary>
    private static readonly (string Id, string Key)[] ByAppId =
    [
        ("Microsoft.Windows.Explorer", "finder"), ("MSEdge", "edge"), ("md.obsidian", "obsidian"),
        ("dev.prism.manager", "prism"), ("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "calculator"),
        ("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", "notes"),
        ("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "terminal"),
        ("Microsoft.ScreenSketch_8wekyb3d8bbwe!App", "snippingtool"),
        ("Microsoft.WindowsStore_8wekyb3d8bbwe!App", "store")
    ];

    private static readonly (string Prefix, string Key)[] ByAppIdPrefix =
    [
        ("Microsoft.WindowsCalculator_", "calculator"), ("Microsoft.WindowsNotepad_", "notes"),
        ("Microsoft.WindowsTerminal", "terminal"), ("Microsoft.ScreenSketch_", "snippingtool"),
        ("Microsoft.WindowsStore_", "store"), ("Microsoft.Windows.Explorer", "finder"),
        ("Microsoft.Photos", "photos"), ("Microsoft.Windows.Photos", "photos"),
        ("Claude_", "claude"), ("TelegramMessengerLLP.TelegramDesktop", "telegram"),
        ("SpotifyAB.SpotifyMusic", "spotify"), ("zoom.us.", "zoom"), ("Discord", "discord")
    ];

    /// <summary>Picture names that have GoldenGate renditions; all other keys use the Big Sur picture.</summary>
    private static readonly HashSet<string> GoldenGate = new(StringComparer.OrdinalIgnoreCase)
    {
        "archive", "blender", "brave", "calculator", "capcut", "chess", "chrome", "claude", "cmake", "crossover",
        "discord", "figma", "finder", "firefox", "flameshot", "heroic", "inkscape", "kate", "kdenlive", "krita",
        "minecraft", "modrinth", "mpv", "notes", "obs", "obsidian", "osu", "photos", "prism", "protonvpn",
        "qbittorrent", "recorder", "retroarch", "roblox", "settings", "snippingtool", "smplayer", "spotify", "steam",
        "store", "taskmanager", "telegram", "terminal", "virtualbox", "vscode", "zoom"
    };

    /// <summary>GoldenGate keys that also ship a 256-pixel rendition (the large app-grid and overlay sizes).</summary>
    private static readonly HashSet<string> LargeKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "brave", "calculator", "chrome", "discord", "firefox", "minecraft", "notes", "spotify", "steam", "telegram",
        "vscode", "zoom"
    };

    /// <summary>Every picture size a GoldenGate key ships.</summary>
    internal static IReadOnlyList<int> SizesFor(string key) =>
        LargeKeys.Contains(key) ? [32, 48, 64, 128, 256] : [32, 48, 64, 128];

    internal static bool HasGoldenGate(string key) => GoldenGate.Contains(key);

    private static readonly Lazy<Dictionary<string, string>> ThemeAssets = new(() =>
    {
        using var stream = typeof(MacIconPack).Assembly.GetManifestResourceStream("GoldenGate.index")!;
        using var reader = new StreamReader(stream);
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            entries.TryAdd(fields[0] + "|" + fields[1], fields[2]);
        }
        return entries;
    });

    private static readonly Dictionary<string, string> ThemeAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["calculator"] = "cal", ["finder"] = "filee", ["notes"] = "textedit", ["discord"] = "dis",
        ["modrinth"] = "modrinth-app", ["obsidian"] = "obsi", ["photos"] = "preview",
        ["protonvpn"] = "proton", ["snippingtool"] = "screenshot", ["spotify"] = "spotify-client",
        ["store"] = "soft", ["taskmanager"] = "resources", ["telegram"] = "tele"
    };

    private static string? ThemeAsset(string key)
    {
        var name = ThemeAliases.GetValueOrDefault(key, key);
        var assets = ThemeAssets.Value;
        var mode = ThemeManager.CurrentTheme == AppTheme.Light ? "light|" : "dark|";
        return assets.GetValueOrDefault(mode + name) ?? assets.GetValueOrDefault("light|" + name);
    }

    private static readonly ConcurrentDictionary<string, BitmapSource?> Loaded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The picture's name for a program path or Windows app id, or null when the packs have none (pure, tested).</summary>
    internal static string? KeyFor(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 1024) return null;
        var trimmed = path.Trim().TrimEnd('\\', '/');
        if (trimmed.StartsWith(InstalledApp.ShellPrefix, StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[InstalledApp.ShellPrefix.Length..];
        var name = Path.GetFileNameWithoutExtension(trimmed);
        if (Path.GetExtension(trimmed).Equals(".exe", StringComparison.OrdinalIgnoreCase) && ByProgram.TryGetValue(name, out var key)) return key;
        foreach (var (id, appKey) in ByAppId)
            if (string.Equals(trimmed, id, StringComparison.OrdinalIgnoreCase)) return appKey;
        foreach (var (prefix, appKey) in ByAppIdPrefix)
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return appKey;
        if (Path.GetExtension(trimmed).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            return ThemeAsset(name) is null ? null : name;
        return ThemeAsset(trimmed) is null ? null : trimmed;
    }

    /// <summary>Every picture name the table points at (a test checks that each file exists).</summary>
    internal static IEnumerable<string> Keys => ByProgram.Values.Distinct(StringComparer.OrdinalIgnoreCase);

    private static readonly ConditionalWeakTable<BitmapSource, BitmapSource> Framed = new();

    /// <summary>A program or app id (not a folder, a document or a web link): the things whose own icon gets the pack's mask (pure, tested).</summary>
    internal static bool IsProgram(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > 1024) return false;
        var trimmed = target.Trim();
        if (trimmed.StartsWith(InstalledApp.ShellPrefix, StringComparison.OrdinalIgnoreCase)) return true;
        if (trimmed.Contains("://") || trimmed.StartsWith("ms-", StringComparison.OrdinalIgnoreCase)) return false;
        var extension = Path.GetExtension(trimmed);
        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return true;
        // An app id such as "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App" has no folder and no file extension of its own.
        return !trimmed.Contains('\\') && !trimmed.Contains('/') && (trimmed.Contains('!') || !trimmed.Contains(' ') && extension.Length is 0 or > 6);
    }

    /// <summary>
    /// The picture of a program the pack does not cover, in the pack's shape: so the dock, the Start menu, the app grid and Alt+Tab
    /// all look alike. A program the pack covers, a folder and anything else are returned as they are (the pack's own picture is
    /// found with <see cref="Find"/>).
    /// </summary>
    internal static BitmapSource? Masked(string? target, BitmapSource? own) =>
        own is null || !Enabled || ShellHelper.IsStandIn(own) || KeyFor(target) is not null || !IsProgram(target) || Directory.Exists(target) ? own : Frame(own);

    /// <summary>
    /// Keep transparent icons full-sized and round off square artwork without adding a background.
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
        var size = Math.Clamp(Math.Max(icon.PixelWidth, icon.PixelHeight), 64, 256);
        var converted = new FormatConvertedBitmap(icon, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
        var full = FillsTheSquare(pixels, converted.PixelWidth, converted.PixelHeight);
        var tile = new Rect(0, 0, size, size);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            if (full) dc.PushClip(new RectangleGeometry(tile, size * 0.195, size * 0.195)); // the pack's corner
            var scale = Math.Min((double)size / icon.PixelWidth, (double)size / icon.PixelHeight);
            var width = icon.PixelWidth * scale;
            var height = icon.PixelHeight * scale;
            dc.DrawImage(icon, new Rect((size - width) / 2, (size - height) / 2, width, height));
            if (full) dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>The rendition closest to <paramref name="pixels"/> that the key ships.</summary>
    private static int NearestSize(string key, int pixels)
    {
        if (!GoldenGate.Contains(key)) return DefaultPixels;
        var wanted = Math.Clamp(pixels, 1, 512);
        var best = DefaultPixels;
        var bestDistance = double.MaxValue;
        foreach (var size in SizesFor(key))
        {
            var distance = Math.Abs(Math.Log((double)size / wanted));
            if (distance < bestDistance - 1e-9) { bestDistance = distance; best = size; }
        }
        return best;
    }

    /// <summary>The pack's picture for this program or app id at about <paramref name="pixels"/> square, or null (pack off, not in the packs).</summary>
    internal static BitmapSource? Find(string? path, int pixels = DefaultPixels)
    {
        if (!Enabled || KeyFor(path) is not { } key) return null;
        return Load(key, pixels);
    }

    /// <summary>One name for every different GoldenGate picture of the current light or dark mode (the dock button picker).</summary>
    internal static IReadOnlyList<string> PackNames() =>
        ThemeAssets.Value.Keys.Select(key => key[(key.IndexOf('|') + 1)..]).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name.Length).ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(ThemeAsset).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>A pack picture picked by name: shown also with the pack switched off, because the person asked for it.</summary>
    internal static BitmapSource? Named(string name, int pixels = DefaultPixels) => ThemeAsset(name) is null ? null : Load(name, pixels);

    private static BitmapSource? Load(string key, int pixels)
    {
        var golden = GoldenGate.Contains(key);
        var asset = ThemeAsset(key);
        var size = asset is not null ? ThemeSizes.First(size => size >= Math.Clamp(pixels, 16, 384))
            : golden ? NearestSize(key, pixels) : DefaultPixels;
        var cacheKey = (asset ?? key) + "|" + size;
        if (Loaded.TryGetValue(cacheKey, out var cached)) return cached;
        BitmapSource? image = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = size;
            bitmap.UriSource = asset is not null
                ? new Uri($"pack://application:,,,/Assets/IconPacks/GoldenGateThemes/{asset}.png", UriKind.Absolute)
                : golden
                ? new Uri($"pack://application:,,,/Assets/IconPacks/GoldenGate/{key}-{size}.png", UriKind.Absolute)
                : new Uri($"pack://application:,,,/Assets/IconPacks/BigSur/{key}.png", UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        catch (Exception ex) when (ex is IOException or UriFormatException or NotSupportedException or FileFormatException or InvalidOperationException)
        {
            AppLog.Write($"Icon pack: {key} ({size}px): {ex.Message}");
        }
        Loaded[cacheKey] = image;
        return image;
    }
}
