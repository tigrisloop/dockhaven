using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

/// <summary>One logo from the bundled set: the glyph (24 x 24 path), the brand colour and how to recognise the app or site.</summary>
internal sealed record BrandIcon(string Id, string Name, string Hex, string Path, string[] Exe, string[] App, string[] Hosts);

/// <summary>
/// "Modern" app icons: for a popular app or site (matched by program name, Windows app id or web address) the dock shows its logo on a
/// shared rounded tile instead of the program's own picture. Logos are from Simple Icons (CC0 1.0); see THIRD_PARTY_NOTICES.md. They are the
/// property of their owners and are shown only for their own app. No match means no change: the original icon stays.
/// </summary>
internal static class BrandIconSet
{
    private sealed record FileData(string? Source, string? License, List<BrandIcon>? Icons);

    private static IReadOnlyList<BrandIcon>? _all;
    private static readonly Dictionary<string, BitmapSource> Rendered = [];
    private const int Size = 256;

    internal static string Source { get; private set; } = "";
    internal static IReadOnlyList<BrandIcon> All => _all ??= Load();

    private static IReadOnlyList<BrandIcon> Load()
    {
        try
        {
            using var stream = typeof(BrandIconSet).Assembly.GetManifestResourceStream("brand-icons.json");
            if (stream is null) return [];
            var data = JsonSerializer.Deserialize<FileData>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            Source = data?.Source ?? "";
            return [.. (data?.Icons ?? []).Where(Valid)];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            AppLog.Write("Brand icons could not be read: " + ex.Message);
            return [];
        }
    }

    private static bool Valid(BrandIcon icon) =>
        !string.IsNullOrEmpty(icon.Id) && icon.Hex is { Length: 6 } && icon.Hex.All(Uri.IsHexDigit) && !string.IsNullOrEmpty(icon.Path)
        && icon.Exe is not null && icon.App is not null && icon.Hosts is not null;

    /// <summary>The logo for a program (path), a Windows app (shell:AppsFolder\id) or a web address; null when there is none.</summary>
    internal static BrandIcon? Match(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > 2048) return null;
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return null;
            var host = uri.Host.ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
            return All.FirstOrDefault(icon => icon.Hosts.Any(h => host == h || host.EndsWith("." + h, StringComparison.Ordinal)));
        }
        const string apps = "shell:appsfolder\\";
        if (target.StartsWith(apps, StringComparison.OrdinalIgnoreCase))
        {
            var id = target[apps.Length..].ToLowerInvariant();
            return All.FirstOrDefault(icon => icon.App.Any(fragment => id.Contains(fragment, StringComparison.Ordinal)));
        }
        string file;
        try { file = System.IO.Path.GetFileName(target).ToLowerInvariant(); }
        catch (ArgumentException) { return null; }
        return file.EndsWith(".exe", StringComparison.Ordinal) ? All.FirstOrDefault(icon => icon.Exe.Contains(file)) : null;
    }

    /// <summary>The tile for a target, or null when there is no logo for it (or Windows is in high contrast, which keeps the original icons).</summary>
    internal static BitmapSource? Render(string? target)
    {
        if (SystemParameters.HighContrast || Match(target) is not { } icon) return null;
        if (Rendered.TryGetValue(icon.Id, out var known)) return known;
        var image = Draw(icon);
        if (image is not null) Rendered[icon.Id] = image;
        return image;
    }

    /// <summary>Brand colour tile (rounded square) with the logo in white, or near-black on a light colour (readable at 4.5:1).</summary>
    internal static BitmapSource? Draw(BrandIcon icon)
    {
        Geometry geometry;
        try { geometry = Geometry.Parse("F1 " + icon.Path); }
        catch (FormatException) { return null; }
        geometry.Freeze();
        var fill = (Color)ColorConverter.ConvertFromString("#" + icon.Hex);
        var glyph = Light(fill) ? Color.FromRgb(0x14, 0x14, 0x14) : Colors.White;
        var tile = new SolidColorBrush(fill);
        var glyphBrush = new SolidColorBrush(glyph);
        // A very dark tile gets a thin light edge so it does not vanish on a dark dock.
        Pen? edge = Luminance(fill) < .12 ? new Pen(new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)), 3) : null;
        var scale = Size * .56 / 24;
        var offset = (Size - 24 * scale) / 2;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(tile, edge, new Rect(6, 6, Size - 12, Size - 12), 56, 56);
            dc.PushTransform(new TranslateTransform(offset, offset));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawGeometry(glyphBrush, null, geometry);
            dc.Pop();
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    internal static double Luminance(Color color) => (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255;
    internal static bool Light(Color color) => Luminance(color) > .72;
}
