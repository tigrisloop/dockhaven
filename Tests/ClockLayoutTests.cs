using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Xunit.Collection("TimeFormat")]
public class ClockLayoutTests
{
    private static double Time(string s) => s.Length * 10;
    private static double Suffix(string s) => s.Length * 5;

    [Fact]
    public void ClockStyleRaisesOneNotificationPerChangeWithTheNewValue()
    {
        var originalStyle = TimeFormat.ClockStyle;
        var observed = new List<int>();
        void RecordStyle() => observed.Add(TimeFormat.ClockStyle);

        try
        {
            TimeFormat.ClockStyle = 0;
            TimeFormat.StyleChanged += RecordStyle;
            TimeFormat.ClockStyle = 0;
            TimeFormat.ClockStyle = 1;
            TimeFormat.ClockStyle = 1;
            TimeFormat.ClockStyle = 0;

            Assert.Equal([1, 0], observed);
        }
        finally
        {
            TimeFormat.StyleChanged -= RecordStyle;
            TimeFormat.ClockStyle = originalStyle;
        }
    }

    [Fact]
    public void TimeBlockIsTheWidestSample() =>
        Assert.Equal(60, ClockLayout.ReservedWidths(false, false, ["00:00", "88:88", "1:00"], [], t => t.Length == 5 ? 60 : 40, Suffix).Time);

    [Fact]
    public void SuffixIsEmptyIn24HourModeWithoutSeconds() =>
        Assert.Equal(0, ClockLayout.ReservedWidths(false, false, ["88:88"], [" AM", " PM"], Time, Suffix).Suffix);

    [Fact]
    public void SuffixHoldsTheWidestAmPmIn12HourMode() =>
        Assert.Equal(15, ClockLayout.ReservedWidths(true, false, ["88:88"], [" AM", " PM"], Time, Suffix).Suffix);

    [Fact]
    public void SecondsAddTwoDigitsToTheSuffix()
    {
        Assert.Equal(10, ClockLayout.ReservedWidths(false, true, ["88:88"], [" AM"], Time, Suffix).Suffix);
        Assert.Equal(25, ClockLayout.ReservedWidths(true, true, ["88:88"], [" AM"], Time, Suffix).Suffix);
    }

    [Fact]
    public void ArabicSamplesAreMeasuredAsGiven()
    {
        var samples = new[] { TimeFormat.Digits("00:00"), TimeFormat.Digits("88:88") };
        var widths = new List<string>();
        ClockLayout.ReservedWidths(false, false, samples, [], s => { widths.Add(s); return 1; }, Suffix);
        Assert.Equal(samples, widths);
    }

    [Fact]
    public void ReservedWidthsDoNotDependOnTheCurrentTime()
    {
        var a = ClockLayout.ReservedWidths(true, true, ["88:88"], [" AM", " PM"], Time, Suffix);
        var b = ClockLayout.ReservedWidths(true, true, ["88:88"], [" AM", " PM"], Time, Suffix);
        Assert.Equal(a, b);
    }
}
