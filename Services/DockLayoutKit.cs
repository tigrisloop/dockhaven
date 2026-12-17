using System.Text.RegularExpressions;

namespace Dockhaven.Services;

/// <summary>How the "this app is running" mark on a dock icon looks. The same choice is used by the main and the extra-display docks.</summary>
public enum IndicatorStyle { Dot, Line, Glow, Dots, None }

/// <summary>Running-indicator maths and the spacer/separator items of the dock. Pure, so it can be tested.</summary>
internal static class DockLayoutKit
{
    internal const string SpacerPrefix = "dockhaven-spacer-";
    internal const string SeparatorPrefix = "dockhaven-separator-";
    internal const int MaxItems = 20;
    private static readonly Regex Id = new("^[0-9a-f]{8,32}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static IndicatorStyle Safe(IndicatorStyle style) => Enum.IsDefined(style) ? style : IndicatorStyle.Dot;

    /// <summary>How many marks to draw: none for an app that is not running; the Dots style shows one per window, up to three.</summary>
    internal static int Marks(IndicatorStyle style, bool running, int windowCount) =>
        !running || style == IndicatorStyle.None ? 0 : style == IndicatorStyle.Dots ? Math.Clamp(windowCount, 1, 3) : 1;

    /// <summary>Size of one mark in device-independent pixels.</summary>
    internal static (double Width, double Height) MarkSize(IndicatorStyle style) => style switch
    {
        IndicatorStyle.Line => (14, 3),
        IndicatorStyle.Glow => (8, 3),
        _ => (4, 4)
    };

    internal static bool HasHalo(IndicatorStyle style) => style == IndicatorStyle.Glow;

    // ---- Spacers and separators (dock items that are not apps) ----

    internal static bool IsSpacer(string? target) => Matches(target, SpacerPrefix);
    internal static bool IsSeparator(string? target) => Matches(target, SeparatorPrefix);
    internal static bool IsLayoutItem(string? target) => IsSpacer(target) || IsSeparator(target);

    internal static string NewTarget(bool separator) => (separator ? SeparatorPrefix : SpacerPrefix) + Guid.NewGuid().ToString("N")[..12];

    private static bool Matches(string? target, string prefix) =>
        target is not null && target.StartsWith(prefix, StringComparison.Ordinal) && Id.IsMatch(target[prefix.Length..]);
}
