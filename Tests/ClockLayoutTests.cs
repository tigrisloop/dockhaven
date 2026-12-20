using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Xunit.Collection("UiText")]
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

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 4)]
    [InlineData(5, 5)]
    [InlineData(6, 5)]
    public void SupportsSixPersistedStyles(int value, int expected) =>
        Assert.Equal(expected, ClockLayout.ClampStyle(value));

    [Fact]
    public void AnalogHandsAdvanceBetweenWholeHours()
    {
        Assert.Equal((97.5, 90d), ClockLayout.HandAngles(new DateTime(2026, 12, 14, 15, 15, 0)));
    }

    [Fact]
    public void SecondCityHandlesDayRolloverAndUnknownZone()
    {
        var now = new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.Zero);
        Assert.Equal(new DateTime(2026, 12, 15, 8, 30, 0), ClockLayout.InZone(now, "Tokyo Standard Time"));
        Assert.Equal(now.DateTime, ClockLayout.InZone(now, "unknown"));
    }

    [Fact]
    public async Task StyleChangesKeepTheAdjacentIconInPlaceHorizontallyAndVertically()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var original = TimeFormat.ClockStyle;
            try
            {
                TestApplication.Ensure();
                var widget = new Dockhaven.Widgets.ClockWidget();
                // WidgetTileButton fixes the height at the dock cell height.
                widget.View.Height = 44;
                foreach (var orientation in Enum.GetValues<System.Windows.Controls.Orientation>())
                {
                    var row = new System.Windows.Controls.StackPanel { Orientation = orientation };
                    var icon = new System.Windows.Controls.Border { Width = 44, Height = 44 };
                    row.Children.Add(widget.View);
                    row.Children.Add(icon);
                    System.Windows.Point? position = null;
                    for (var style = ClockLayout.Stacked; style <= ClockLayout.Minimal; style++)
                    {
                        TimeFormat.ClockStyle = style;
                        widget.UpdateClock(new DateTime(2026, 12, 14, 23, style, 30));
                        row.Measure(new System.Windows.Size(500, 500));
                        row.Arrange(new System.Windows.Rect(row.DesiredSize));
                        var actual = icon.TranslatePoint(new System.Windows.Point(), row);
                        position ??= actual;
                        Assert.Equal(position.Value, actual);
                    }
                    TimeFormat.ClockStyle = ClockLayout.Dual;
                    widget.UpdateClock(new DateTime(2026, 12, 14, 23, 59, 30));
                    var dualWidth = widget.View.Width;
                    Assert.True(dualWidth > ClockLayout.TileWidth(TimeFormat.DateStyle));
                    widget.UpdateClock(new DateTime(2026, 12, 15, 0, 0, 30));
                    Assert.Equal(dualWidth, widget.View.Width);
                    var dual = Assert.IsType<System.Windows.Controls.Grid>(
                        Assert.IsType<System.Windows.Controls.Grid>(Assert.IsType<System.Windows.Controls.Button>(widget.View).Content).Children[1]);
                    var local = Assert.IsType<System.Windows.Controls.StackPanel>(dual.Children[0]);
                    var remote = Assert.IsType<System.Windows.Controls.StackPanel>(dual.Children[1]);
                    static System.Windows.Controls.TextBlock Line(System.Windows.Controls.StackPanel zone, int index) =>
                        Assert.IsType<System.Windows.Controls.TextBlock>(Assert.IsType<System.Windows.Controls.Viewbox>(zone.Children[index]).Child);
                    Assert.Equal(Line(local, 1).FontSize, Line(remote, 1).FontSize);
                    var culture = System.Globalization.CultureInfo.GetCultureInfo(UiText.Get("CultureName"));
                    Assert.Equal(TimeFormat.Digits(new DateTime(2026, 12, 15).ToString("D", culture)), Line(local, 2).Text);
                    var city = Dockhaven.Widgets.WorldClockWidget.Cities.First(c => c.Key == TimeFormat.ClockCity);
                    var remoteDate = ClockLayout.InZone(new DateTimeOffset(new DateTime(2026, 12, 15, 0, 0, 30)), city.Zone);
                    Assert.Equal(TimeFormat.Digits(remoteDate.ToString("D", culture)), Line(remote, 2).Text);
                    row.Children.Clear();
                }
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
            finally { TimeFormat.ClockStyle = original; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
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
    public void SecondsReserveTheirSeparatorAndTwoDigits()
    {
        Assert.Equal(15, ClockLayout.ReservedWidths(false, true, ["88:88"], [" AM"], Time, Suffix).Suffix);
        Assert.Equal(30, ClockLayout.ReservedWidths(true, true, ["88:88"], [" AM"], Time, Suffix).Suffix);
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
