using Dockhaven.Models;
using Dockhaven.Services;
using System.Windows.Input;
using Xunit;

namespace Dockhaven.Tests;

public class StandbyLogicTests
{
    [Theory]
    [InlineData(21, 59, false), InlineData(22, 0, true), InlineData(3, 0, true), InlineData(5, 59, true), InlineData(6, 0, false), InlineData(12, 0, false)]
    public void NightIsTenAtNightToSix(int hour, int minute, bool night) =>
        Assert.Equal(night, StandbyLogic.IsNight(new DateTime(2026, 12, 20, hour, minute, 0)));

    [Fact]
    public void PixelShiftStaysSmallAndCycles()
    {
        var seen = Enumerable.Range(0, 18).Select(StandbyLogic.PixelShift).ToList();
        Assert.All(seen, p => Assert.True(Math.Abs(p.X) <= 14 && Math.Abs(p.Y) <= 14));
        Assert.True(seen.Distinct().Count() > 1);
        Assert.Equal(seen[0], seen[9]);
        Assert.Equal((0, 0), StandbyLogic.PixelShift(0));
    }

    [Fact]
    public void AutoStartNeedsChargerIdleAndNothingInTheWay()
    {
        var five = TimeSpan.FromMinutes(5);
        Assert.True(StandbyLogic.ShouldAutoStart(true, five, false, false, false, false));
        Assert.False(StandbyLogic.ShouldAutoStart(false, five, false, false, false, false));                          // on battery
        Assert.False(StandbyLogic.ShouldAutoStart(true, five - TimeSpan.FromSeconds(1), false, false, false, false));  // not idle long enough
        Assert.False(StandbyLogic.ShouldAutoStart(true, five, true, false, false, false));                            // a full-screen app
        Assert.False(StandbyLogic.ShouldAutoStart(true, five, false, true, false, false));                            // locked or display off
        Assert.False(StandbyLogic.ShouldAutoStart(true, five, false, false, true, false));                            // already open
        Assert.False(StandbyLogic.ShouldAutoStart(true, five, false, false, false, true));                            // the person closed it this spell
    }

    [Fact]
    public void DisplayChoiceFallsBackToTheMainOne()
    {
        var displays = new[] { "main", "left", "right" };
        Assert.Equal("left", StandbyLogic.Pick(displays, d => d, "LEFT"));
        Assert.Equal("main", StandbyLogic.Pick(displays, d => d, ""));
        Assert.Equal("main", StandbyLogic.Pick(displays, d => d, "unplugged"));
    }

    [Fact]
    public void OldSettingsLeaveStandbyOff()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<DockSettings>("{}")!;
        Assert.Equal((false, "", false, false), (old.StandbyHotkey, old.StandbyDisplay, old.StandbyAuto, old.StandbyKeepAwake));
    }

    [Fact]
    public void DisplayChoiceNeverReturnsAnEmptyStruct()
    {
        // Display is a struct: FirstOrDefault(...) ?? first would return default (handle 0) when nothing matches.
        var main = new Display(1, @"\\.\DISPLAY1", new System.Windows.Int32Rect(0, 0, 1920, 1040), true);
        var side = new Display(2, @"\\.\DISPLAY2", new System.Windows.Int32Rect(1920, 0, 1920, 1040), false, "iface-2");
        Display[] displays = [main, side];
        Assert.Equal(main, StandbyLogic.Pick(displays, d => d.Key, ""));
        Assert.Equal(main, StandbyLogic.Pick(displays, d => d.Key, null));
        Assert.Equal(main, StandbyLogic.Pick(displays, d => d.Key, "unplugged"));
        Assert.Equal(side, StandbyLogic.Pick(displays, d => d.Key, "IFACE-2"));
        Assert.NotEqual(0, StandbyLogic.Pick(displays, d => d.Key, "").Handle);
    }

    [Theory]
    [InlineData(Key.A, false, true), InlineData(Key.Escape, false, true), InlineData(Key.Escape, true, true)]
    [InlineData(Key.Enter, false, true), InlineData(Key.Space, false, true)]
    [InlineData(Key.Enter, true, false), InlineData(Key.Space, true, false)]       // pressing a player button
    [InlineData(Key.Tab, false, false), InlineData(Key.Tab, true, false)]           // moving between the buttons
    [InlineData(Key.LeftCtrl, false, false), InlineData(Key.RightShift, false, false), InlineData(Key.LWin, false, false)]
    [InlineData(Key.CapsLock, false, false), InlineData(Key.Insert, false, false)] // Narrator keys
    public void OnlyRealKeysCloseStandby(Key key, bool onButton, bool closes) => Assert.Equal(closes, StandbyLogic.KeyCloses(key, onButton));

    [Theory]
    [InlineData(1, 0, true), InlineData(1, 8, true), InlineData(0, 1, false), InlineData(0, 8, false), InlineData(0, 128, true), InlineData(0, 255, false)]
    public void AComputerWithoutABatteryIsOnMains(int acLine, int flag, bool onMains) => Assert.Equal(onMains, StandbyLogic.OnMains((byte)acLine, (byte)flag));

    [Theory]
    [InlineData(1, false), InlineData(2, true), InlineData(3, true), InlineData(4, true), InlineData(5, false), InlineData(6, false), InlineData(7, false)]
    public void OnlyGamesVideosAndPresentationsAreFullScreen(int state, bool busy) => Assert.Equal(busy, FullScreen.IsBusyState(state));

    [Theory]
    [InlineData(2, false, false)] // a reminder pop-up: "busy", but nothing covers a display
    [InlineData(2, true, true), InlineData(3, false, true), InlineData(4, false, true), InlineData(5, true, false)]
    public void AReminderPopUpIsNotAFullScreenApp(int state, bool covered, bool expected) => Assert.Equal(expected, FullScreen.Covered(state, () => covered));

    [Fact]
    public void AHeldShortcutKeyDoesNotCloseWhatItOpened()
    {
        Assert.False(StandbyLogic.KeyCloses(Key.S, playerButtonFocused: false, repeat: true));
        Assert.True(StandbyLogic.KeyCloses(Key.S, playerButtonFocused: false));
    }

    [Theory]
    [InlineData(1920, 1080), InlineData(1720, 720), InlineData(3440, 1440), InlineData(5120, 1440), InlineData(1280, 1024), InlineData(1080, 1920), InlineData(1440, 3440), InlineData(960, 540), InlineData(540, 960), InlineData(1000, 1000)]
    public void ThePictureFitsTheScreen(double width, double height)
    {
        var s = StandbyLogic.Measure(width, height);
        var across = s.Stacked ? s.CardWidth : 3 * (s.CardWidth + s.Gap);
        var down = s.Stacked ? 3 * (s.CardHeight + s.Gap) : s.CardHeight + s.Gap;
        Assert.InRange(across, 1, width);
        Assert.InRange(s.Time * 3.1, 1, width); // "20:48", the widest clock, in the app's font
        // Clock, date, Hijri date, the space over the cards, the cards, and the hint under them with the 14 pixel drift.
        var used = s.Time * 1.12 + (s.Date + s.Hijri) * 1.4 + s.Unit * 0.081 + down;
        Assert.InRange(used / 2 + 14 + s.Unit * 0.03 + s.Small * 1.4, 1, height / 2);
        Assert.True(s.Small >= 12 && s.Sub >= 12 && s.Lyric >= 12);
    }

    [Theory]
    [InlineData("en-US", "Tuesday, 22 December"), InlineData("tr-TR", "22 Aralık Salı"), InlineData("de-DE", "Dienstag, 22. Dezember")]
    public void TheDateIsWrittenTheLanguagesWay(string culture, string text)
    {
        var info = System.Globalization.CultureInfo.GetCultureInfo(culture);
        Assert.Equal(text, new DateTime(2026, 12, 22).ToString(StandbyLogic.DateFormat(info), info));
    }

    [Fact]
    public void TheLyricIsLookedAtWhenTheNextLineComesAndAtLeastEverySecond()
    {
        Assert.Equal(TimeSpan.FromSeconds(0.5), StandbyLogic.NextLyricCheck(10, 10.5));
        Assert.Equal(TimeSpan.FromSeconds(1), StandbyLogic.NextLyricCheck(10, 60));
        Assert.Equal(TimeSpan.FromSeconds(1), StandbyLogic.NextLyricCheck(10, null));
        Assert.Equal(TimeSpan.FromSeconds(0.05), StandbyLogic.NextLyricCheck(10, 9));
    }
}
