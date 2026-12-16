using System.IO;
namespace Dockhaven.Services;

/// <summary>
/// The radial menu's items and geometry. An item is a text token: "action:&lt;id&gt;" (one of the hot corner actions), "workspace:&lt;id&gt;" or
/// "app:&lt;full path&gt;". Settings come from a file, so every token is checked; an app path must pass <see cref="ShortcutPolicy"/>.
/// </summary>
public static class RadialMenuModel
{
    public const int MaxItems = 8;
    public static readonly string[] Actions = ["quicksearch", "launcher", "overview", "desktops", "showdesktop", "lock"];

    /// <summary>What the menu holds until the user edits it: the built-in actions.</summary>
    public static readonly IReadOnlyList<string> Defaults = [.. Actions.Select(a => "action:" + a)];

    public static IReadOnlyList<string> Clean(IReadOnlyList<string>? items)
    {
        if (items is null) return Defaults;
        return items.Where(Valid).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxItems).ToList();
    }

    internal static bool Valid(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 300 || token.Any(char.IsControl)) return false;
        var colon = token.IndexOf(':');
        if (colon <= 0) return false;
        var kind = token[..colon];
        var value = token[(colon + 1)..];
        return kind switch
        {
            "action" => Actions.Contains(value),
            "workspace" => value.Length is > 0 and <= 64 && value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'),
            "app" => ShortcutPolicy.Allowed(value) && Path.IsPathFullyQualified(value),
            _ => false
        };
    }

    /// <summary>Which item the pointer is over, with item 0 at the top and the rest clockwise; -1 inside the dead centre or when there are no items.</summary>
    public static int IndexAt(double dx, double dy, int count, double innerRadius)
    {
        if (count <= 0 || dx * dx + dy * dy < innerRadius * innerRadius) return -1;
        var angle = Math.Atan2(dx, -dy); // 0 = up, clockwise positive
        if (angle < 0) angle += 2 * Math.PI;
        var slice = 2 * Math.PI / count;
        return (int)((angle + slice / 2) / slice) % count;
    }

    /// <summary>The centre of item <paramref name="index"/> on a ring of <paramref name="radius"/> around (0, 0).</summary>
    public static (double X, double Y) ItemCenter(int index, int count, double radius)
    {
        var angle = 2 * Math.PI * index / Math.Max(1, count);
        return (Math.Sin(angle) * radius, -Math.Cos(angle) * radius);
    }

    /// <summary>Moves a centre so the whole ring (radius + margin) stays inside the screen rectangle.</summary>
    public static (double X, double Y) KeepOnScreen(double x, double y, double reach, double left, double top, double right, double bottom) =>
        (Math.Clamp(x, left + reach, Math.Max(left + reach, right - reach)), Math.Clamp(y, top + reach, Math.Max(top + reach, bottom - reach)));
}
