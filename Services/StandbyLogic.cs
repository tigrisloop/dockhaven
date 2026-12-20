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

    /// <summary>The first display of <paramref name="displays"/> named by the setting (an id or key), else the first (the main one comes first).</summary>
    internal static T Pick<T>(IReadOnlyList<T> displays, Func<T, string?> key, string? wanted) where T : notnull =>
        displays.FirstOrDefault(d => !string.IsNullOrEmpty(wanted) && string.Equals(key(d), wanted, StringComparison.OrdinalIgnoreCase)) ?? displays[0];
}
