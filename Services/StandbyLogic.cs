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
    /// </summary>
    internal static bool KeyCloses(Key key, bool playerButtonFocused) => key switch
    {
        Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin
            or Key.CapsLock or Key.Insert or Key.NumLock or Key.Scroll or Key.System or Key.Tab or Key.DeadCharProcessed or Key.ImeProcessed => false,
        Key.Enter or Key.Space => !playerButtonFocused,
        _ => true
    };

    /// <summary>On mains power: plugged in, or a PC with no battery at all (a desktop is always on the mains).</summary>
    internal static bool OnMains(byte acLineStatus, byte batteryFlag) => acLineStatus == 1 || (batteryFlag != 255 && (batteryFlag & 128) != 0);
}
