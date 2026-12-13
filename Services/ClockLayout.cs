namespace Dockhaven.Services;

/// <summary>Sizes the clock tile reserves so the dock does not shift as the time ticks.</summary>
internal static class ClockLayout
{
    /// <summary>
    /// The width of the time block (the widest sample) and of the suffix block (the widest AM/PM sample in 12-hour mode,
    /// plus the width of two seconds digits when seconds are shown).
    /// </summary>
    internal static (double Time, double Suffix) ReservedWidths(bool use12, bool seconds,
        IReadOnlyList<string> timeSamples, IReadOnlyList<string> suffixSamples,
        Func<string, double> measureTime, Func<string, double> measureSuffix)
    {
        double time = timeSamples.Count == 0 ? 0 : timeSamples.Max(measureTime);
        double suffix = 0;
        if (use12 && suffixSamples.Count > 0) suffix += suffixSamples.Max(measureSuffix);
        if (seconds) suffix += measureSuffix("88");
        return (time, suffix);
    }
}
