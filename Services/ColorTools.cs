using System.Globalization;

namespace Dockhaven.Services;

/// <summary>Colour text for the picker: the copy formats and the WCAG contrast between two colours. Pure, so it is tested without a window.</summary>
internal static class ColorTools
{
    internal static readonly string[] Formats = ["hex", "rgb", "hsl", "css"];

    internal static bool TryParse(string? hex, out (byte R, byte G, byte B) rgb)
    {
        rgb = default;
        var text = (hex ?? "").Trim().TrimStart('#');
        if (text.Length == 3) text = string.Concat(text.Select(c => $"{c}{c}"));
        if (text.Length != 6 || !int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)) return false;
        rgb = ((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    internal static string CleanFormat(string? format) => Formats.Contains(format) ? format! : "hex";

    /// <summary>"#RRGGBB", "rgb(r, g, b)", "hsl(h, s%, l%)" or the CSS declaration "color: #rrggbb;". Text that is not a colour comes back unchanged.</summary>
    internal static string Format(string hex, string? format)
    {
        if (!TryParse(hex, out var c)) return hex;
        var upper = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        switch (CleanFormat(format))
        {
            case "rgb": return $"rgb({c.R}, {c.G}, {c.B})";
            case "hsl":
                var (h, s, l) = ToHsl(c);
                return $"hsl({h}, {s}%, {l}%)";
            case "css": return $"color: {upper.ToLowerInvariant()};";
            default: return upper;
        }
    }

    internal static (int H, int S, int L) ToHsl((byte R, byte G, byte B) c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        var d = max - min;
        if (d == 0) return (0, 0, (int)Math.Round(l * 100));
        var s = d / (1 - Math.Abs(2 * l - 1));
        var h = max == r ? ((g - b) / d + (g < b ? 6 : 0)) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((int)Math.Round(h * 60) % 360, (int)Math.Round(s * 100), (int)Math.Round(l * 100));
    }

    /// <summary>WCAG relative luminance.</summary>
    internal static double Luminance((byte R, byte G, byte B) c)
    {
        static double Channel(byte value)
        {
            var v = value / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    /// <summary>The WCAG contrast ratio, 1 to 21; 0 when either text is not a colour.</summary>
    internal static double Contrast(string a, string b)
    {
        if (!TryParse(a, out var x) || !TryParse(b, out var y)) return 0;
        double l1 = Luminance(x), l2 = Luminance(y);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    /// <summary>"AAA" (7:1), "AA" (4.5:1), "large" (3:1, big text only) or "fail".</summary>
    internal static string Grade(double ratio) => ratio >= 7 ? "AAA" : ratio >= 4.5 ? "AA" : ratio >= 3 ? "large" : "fail";

    internal const int MaxPinned = 12;

    /// <summary>The pinned colours after pinning or unpinning one: no repeats, at most twelve, the newest pin first.</summary>
    internal static IReadOnlyList<string> TogglePin(IReadOnlyList<string>? pinned, string hex)
    {
        var list = (pinned ?? []).ToList();
        if (list.RemoveAll(c => string.Equals(c, hex, StringComparison.OrdinalIgnoreCase)) == 0) list.Insert(0, hex);
        return list.Take(MaxPinned).ToList();
    }
}
