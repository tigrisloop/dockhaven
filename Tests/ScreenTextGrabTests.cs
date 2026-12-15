using System.Globalization;
using System.Windows;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class ScreenTextGrabTests : IDisposable
{
    private readonly AppLanguage _before = UiText.Current.Language;
    public void Dispose() => UiText.Current.SetLanguage(_before);

    [Fact]
    public void ADragInAnyDirectionGivesTheSameRectangle()
    {
        var a = ScreenTextGrab.Selection(new Point(10, 20), new Point(110, 70), 1, 1, 1920, 1080);
        var b = ScreenTextGrab.Selection(new Point(110, 70), new Point(10, 20), 1, 1, 1920, 1080);
        var c = ScreenTextGrab.Selection(new Point(110, 20), new Point(10, 70), 1, 1, 1920, 1080);
        Assert.Equal(new Int32Rect(10, 20, 100, 50), a);
        Assert.Equal(a, b);
        Assert.Equal(a, c);
    }

    [Fact]
    public void ScalingTurnsDeviceIndependentUnitsIntoPixels()
    {
        // A 150% screen: the window is 1280 wide for a 1920-pixel picture.
        var rect = ScreenTextGrab.Selection(new Point(100, 40), new Point(300, 80), 1.5, 1.5, 1920, 1080);
        Assert.Equal(new Int32Rect(150, 60, 300, 60), rect);
    }

    [Fact]
    public void ADragPastTheEdgeIsKeptInsideThePicture()
    {
        var rect = ScreenTextGrab.Selection(new Point(-50, -50), new Point(5000, 4000), 1, 1, 1920, 1080)!.Value;
        Assert.Equal(new Int32Rect(0, 0, 1920, 1080), rect);
    }

    [Theory]
    [InlineData(5, 5, 6, 6)]       // a click
    [InlineData(5, 5, 100, 6)]     // a line
    [InlineData(5, 5, 5, 5)]
    public void AClickOrAThinSliverIsNotASelection(double x1, double y1, double x2, double y2) =>
        Assert.Null(ScreenTextGrab.Selection(new Point(x1, y1), new Point(x2, y2), 1, 1, 1920, 1080));

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public void NonsenseNumbersAreRefused(double x, double y) =>
        Assert.Null(ScreenTextGrab.Selection(new Point(x, y), new Point(100, 100), 1, 1, 1920, 1080));

    [Fact]
    public void BadScalesOrSizesAreRefused()
    {
        Assert.Null(ScreenTextGrab.Selection(new Point(0, 0), new Point(100, 100), 0, 1, 1920, 1080));
        Assert.Null(ScreenTextGrab.Selection(new Point(0, 0), new Point(100, 100), 1, -1, 1920, 1080));
        Assert.Null(ScreenTextGrab.Selection(new Point(0, 0), new Point(100, 100), 1, 1, 0, 1080));
    }

    [Theory]
    [InlineData("ar", new[] { "en-US", "ar-SA" }, new string[0], "ar-SA")]            // interface language wins (same base)
    [InlineData("tr", new[] { "en-US", "tr-TR" }, new[] { "en-US" }, "tr-TR")]
    [InlineData("tr", new[] { "en-US" }, new[] { "de-DE", "en-GB" }, "en-US")]        // none for Turkish: the user's own languages, in order
    [InlineData("tr", new[] { "ja-JP" }, new[] { "fr-FR" }, "ja-JP")]                 // otherwise whatever Windows has
    [InlineData("en", new[] { "en-GB", "en-US" }, new string[0], "en-GB")]
    public void TheRecognizerFollowsTheInterfaceThenTheUsersLanguages(string ui, string[] available, string[] user, string expected) =>
        Assert.Equal(expected, ScreenTextGrab.PickLanguage(available, ui, user));

    [Fact]
    public void WithNoRecognizerThereIsNoLanguage() => Assert.Null(ScreenTextGrab.PickLanguage([], "en", ["en-US"]));

    [Fact]
    public void QuickSearchFindsTheCommandInThreeLanguages()
    {
        foreach (var (language, query) in new[] { (AppLanguage.English, "screen text"), (AppLanguage.English, "ocr"), (AppLanguage.Turkish, "ekrandan metin"), (AppLanguage.Arabic, "نص الشاشة") })
        {
            UiText.Current.SetLanguage(language);
            var compare = CultureInfo.GetCultureInfo(UiText.ContentLanguage.IetfLanguageTag).CompareInfo;
            var hit = WindowsCommands.Find(query, compare, WindowsCommands.Available(true)).OrderBy(m => m.Rank).First();
            Assert.Equal(SystemCommandId.CopyScreenText, hit.Command.Id);
            Assert.False(hit.Command.NeedsConfirmation);
        }
    }

    [Fact]
    public void TheHotkeyIsOffByDefaultSoNoKeyIsTakenFromOtherApps() => Assert.False(new DockSettings().ScreenTextHotkey);
}
