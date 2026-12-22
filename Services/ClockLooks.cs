using System.Globalization;

namespace Dockhaven.Services;

/// <summary>
/// The looks of the dock clock (Classic keeps today's layouts) and what they need to know: the options, the digits of the time in
/// 12 or 24 hours (also Arabic-Indic), the ring's fill, the hands' angles, night dimming and the width of the tile. Pure, so it is tested without a window.
/// </summary>
internal static class ClockLooks
{
    internal static readonly string[] All = ["classic", "flip", "glass", "neon", "arabic", "ring", "minimal", "lcd"];
    internal static readonly string[] Fonts = ["default", "naskh", "kufi", "mono", "serif"];
    /// <summary>"" is automatic (the theme's text color; the accent for neon and the ring).</summary>
    internal static readonly string[] Colors = ["", "#FFFFFF", "#0A84FF", "#30D158", "#FFB340", "#FF453A", "#FF6FB1"];
    internal static readonly string[] ColorNames = ["Auto", "White", "Blue", "Green", "Amber", "Red", "Pink"];
    internal static readonly int[] Sizes = [80, 100, 120];

    /// <summary>What a look needs from the settings. The 12/24-hour and seconds choices are the clock's existing ones.</summary>
    internal sealed record Options(string Look, string Color, int Size, string Font, bool Shadow, bool Use12, bool Seconds)
    {
        internal static Options From(Models.WidgetSettings widgets, bool use12) =>
            new(Clean(widgets.ClockLook), CleanColor(widgets.ClockColor), CleanSize(widgets.ClockSize), CleanFont(widgets.ClockFont), widgets.ClockShadow, use12, widgets.ShowSeconds);
    }

    internal sealed record Parts(string Hour, string Minute, string Seconds, string Suffix);

    internal static string Clean(string? look) => All.Contains(look) ? look! : "classic";
    internal static string CleanFont(string? font) => Fonts.Contains(font) ? font! : "default";

    internal static string CleanColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color[1..].All(Uri.IsHexDigit) ? color.ToUpperInvariant() : "";

    internal static int CleanSize(int size) => Sizes.OrderBy(s => Math.Abs(s - size)).First();

    /// <summary>The hour (two digits in 24-hour mode, none padded in 12-hour mode), minutes, seconds and AM/PM, in Arabic-Indic digits when asked.</summary>
    internal static Parts Format(DateTime now, bool use12, bool seconds, bool arabicDigits)
    {
        var hour = use12 ? (now.Hour % 12 == 0 ? 12 : now.Hour % 12).ToString(CultureInfo.InvariantCulture) : now.Hour.ToString("00", CultureInfo.InvariantCulture);
        var suffix = !use12 ? "" : arabicDigits ? (now.Hour < 12 ? "ص" : "م") : (now.Hour < 12 ? "AM" : "PM");
        return new Parts(Digits(hour, arabicDigits), Digits(now.Minute.ToString("00", CultureInfo.InvariantCulture), arabicDigits),
            seconds ? Digits(now.Second.ToString("00", CultureInfo.InvariantCulture), arabicDigits) : "", suffix);
    }

    /// <summary>The flip clock's hour: always two cards, so a one-digit 12-hour time shows "08", never an empty card.</summary>
    internal static string FlipHour(string hour, bool arabicDigits) => hour.PadLeft(2, arabicDigits ? '٠' : '0');

    internal static string Digits(string text, bool arabic) => !arabic ? text : string.Concat(text.Select(c => c is >= '0' and <= '9' ? (char)('٠' + (c - '0')) : c));

    /// <summary>The time as Narrator should say it, in the interface language's own style ("5:03 PM", "17:03").</summary>
    internal static string Spoken(DateTime now, bool use12, CultureInfo culture) =>
        now.ToString(use12 ? "h:mm tt" : "HH:mm", culture);

    /// <summary>How full the ring is: the minutes of the hour (and the seconds, when they are shown); never empty.</summary>
    internal static double RingFraction(DateTime now, bool seconds) =>
        Math.Clamp((now.Minute + (seconds ? now.Second / 60d : 0)) / 60d, 1 / 60d, 1);

    /// <summary>Hour, minute and second hand angles in degrees (the second hand rests at 0 when seconds are off).</summary>
    internal static (double Hour, double Minute, double Second) Hands(DateTime now, bool seconds)
    {
        var (hour, minute) = ClockLayout.HandAngles(now);
        return (hour, minute, seconds ? now.Second * 6 : 0);
    }

    /// <summary>Neon glows less at night.</summary>
    internal static double NightDim(DateTime now) => StandbyLogic.IsNight(now) ? 0.55 : 1;

    /// <summary>The tile's width for a look at a size (the height is the dock's).</summary>
    internal static double TileWidth(string look, int size, bool use12, bool seconds)
    {
        var extra = (use12 ? 14 : 0) + (seconds ? 16 : 0);
        var scale = size / 100d;
        return Math.Round(look switch
        {
            "flip" => 92 + extra,
            "glass" => 52,
            "neon" => 96 + extra,
            "arabic" => 96 + extra,
            "ring" => 54,
            "minimal" => 66 + extra,
            "lcd" => 100 + extra,
            _ => 122
        } * (look == "classic" ? 1 : scale));
    }

    internal static string FontFamilyFor(string font, string look) => font switch
    {
        "naskh" => "Traditional Arabic, Sakkal Majalla, Segoe UI",
        "kufi" => "Dubai, Tajawal, Segoe UI",
        "mono" => "Cascadia Mono, Consolas",
        "serif" => "Georgia, Cambria",
        _ => look switch { "arabic" => "Traditional Arabic, Sakkal Majalla, Segoe UI", "lcd" => "Cascadia Mono, Consolas", _ => "" }
    };
}
