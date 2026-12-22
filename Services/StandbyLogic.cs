using System.Globalization;
using System.Windows.Input;

namespace Dockhaven.Services;

/// <summary>The decisions of the Standby screen that need no window: night, the drift against burn-in, and when it may open by itself.</summary>
internal static class StandbyLogic
{
    internal static readonly TimeSpan IdleBeforeAuto = TimeSpan.FromMinutes(5);
    private static readonly (int X, int Y)[] Drift = [(0, 0), (14, 0), (14, 14), (0, 14), (-14, 14), (-14, 0), (-14, -14), (0, -14), (14, -14)];

    /// <summary>Night mode: from 22:00 until 06:00 the screen dims and turns amber.</summary>
    internal static bool IsNight(DateTime now) => now.Hour >= 22 || now.Hour < 6;

    /// <summary>The picture's offset in pixels for the n-th step: it wanders a few pixels so no pixel stays lit by the same thing for hours.</summary>
    internal static (int X, int Y) PixelShift(int step) => Drift[Math.Abs(step) % Drift.Length];

    /// <summary>
    /// May Standby open by itself now: only on the charger, after five idle minutes, with no full-screen app in front, an unlocked session,
    /// and not again after the person closed it during this same idle spell.
    /// </summary>
    internal static bool ShouldAutoStart(bool onCharger, TimeSpan idle, bool fullScreenInFront, bool sessionPaused, bool alreadyOpen, bool closedThisSpell) =>
        onCharger && idle >= IdleBeforeAuto && !fullScreenInFront && !sessionPaused && !alreadyOpen && !closedThisSpell;

    /// <summary>
    /// The display named by the setting (an id or key), else the first (the main one comes first). Displays are structs: a search that
    /// returns "default" when nothing matches would hand back an empty display (handle 0) that no window can be moved to.
    /// </summary>
    internal static T Pick<T>(IReadOnlyList<T> displays, Func<T, string?> key, string? wanted)
    {
        if (!string.IsNullOrEmpty(wanted))
            foreach (var display in displays)
                if (string.Equals(key(display), wanted, StringComparison.OrdinalIgnoreCase)) return display;
        return displays[0];
    }

    /// <summary>
    /// Does this key close Standby. Any key does, except the ones a screen reader and the keyboard need: modifiers, Caps Lock and Insert
    /// (the Narrator keys), Tab (moves between the player buttons), and Enter or Space while a player button has the focus (they press it).
    /// A key held down repeats: that is still the press that opened Standby (the S of Alt+Shift+S), not a new one.
    /// </summary>
    internal static bool KeyCloses(Key key, bool playerButtonFocused, bool repeat = false) => !repeat && key switch
    {
        Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin
            or Key.CapsLock or Key.Insert or Key.NumLock or Key.Scroll or Key.System or Key.Tab or Key.DeadCharProcessed or Key.ImeProcessed => false,
        Key.Enter or Key.Space => !playerButtonFocused,
        _ => true
    };

    /// <summary>Every size of the Standby picture, in the window's own units (so display scaling is already in them).</summary>
    internal readonly record struct Sizes(bool Stacked, double Unit, double Time, double Date, double Hijri, double Small,
        double CardWidth, double CardHeight, double Gap, double Pad, double Picture, double Head, double Sub, double Lyric, double Button);

    /// <summary>
    /// The sizes for a screen: three cards beside each other on a wide one, under each other on a tall one. The unit is the shorter side,
    /// less when the shape is nearly square, so the picture always fits; no text goes under 12.
    /// </summary>
    internal static Sizes Measure(double width, double height)
    {
        var stacked = width < height;
        var unit = Math.Max(1, stacked ? Math.Min(width, height / 1.45) : Math.Min(height, width / 1.65));
        var gap = unit * 0.024;
        double Text(double share) => Math.Max(12, unit * share);
        return new Sizes(stacked, unit,
            Time: stacked ? Math.Min(width * 0.33, height * 0.2) : Math.Min(height * 0.3, width * 0.22),
            Date: Text(0.042), Hijri: Text(0.028), Small: Text(0.02),
            CardWidth: stacked ? Math.Min(width * 0.86, unit * 0.8) : Math.Min(unit * 0.62, (width * 0.94 - 3 * gap) / 3),
            CardHeight: unit * 0.222, Gap: gap, Pad: unit * 0.024, Picture: unit * 0.092,
            Head: Text(0.036), Sub: Text(0.024), Lyric: Text(0.0215), Button: unit * 0.05);
    }

    /// <summary>Day and date the way the language writes them: "Tuesday, 22 December", "22 Aralık Salı", an Arabic comma in Arabic script.</summary>
    internal static string DateFormat(CultureInfo culture)
    {
        var day = culture.TwoLetterISOLanguageName == "en" ? "d MMMM" : culture.DateTimeFormat.MonthDayPattern;
        return culture.TwoLetterISOLanguageName switch
        {
            "tr" => day + " dddd",
            "ar" or "fa" or "ur" or "ku" or "ckb" => "dddd، " + day,
            "zh" or "ja" or "ko" => day + " dddd",
            _ => "dddd, " + day
        };
    }

    /// <summary>When to look at the lyrics again: at the next line, within a second (a seek shows late by no more than that).</summary>
    internal static TimeSpan NextLyricCheck(double position, double? nextLine) =>
        TimeSpan.FromSeconds(Math.Clamp((nextLine ?? position + 1) - position, 0.05, 1));

    /// <summary>On mains power: plugged in, or a PC with no battery at all (a desktop is always on the mains).</summary>
    internal static bool OnMains(byte acLineStatus, byte batteryFlag) => acLineStatus == 1 || (batteryFlag != 255 && (batteryFlag & 128) != 0);
}
