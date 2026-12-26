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
