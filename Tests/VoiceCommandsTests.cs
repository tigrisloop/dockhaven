using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class VoiceCommandsTests
{
    private static readonly (string Name, string Target)[] Apps = [("Google Chrome", @"C:\chrome.exe"), ("Notepad", @"C:\notepad.exe")];

    [Fact]
    public void PhrasesAreAClosedListFromTheAppNames()
    {
        var phrases = VoiceCommands.Phrases("en-US", Apps.Select(a => a.Name));
        Assert.Contains("open Google Chrome", phrases);
        Assert.Contains("switch to Notepad", phrases);
        Assert.Contains("close Notepad", phrases);
        Assert.Contains("show desktop", phrases);
        Assert.Equal(4 + 6, phrases.Count);
    }

    [Fact]
    public void NamesAreCleanedDedupedAndCapped()
    {
        Assert.Equal("Visual Studio Code", VoiceCommands.SpeakableName("  Visual-Studio   (Code)!! "));
        Assert.Equal("", VoiceCommands.SpeakableName("***"));
        Assert.Equal(VoiceCommands.MaxNameLength, VoiceCommands.SpeakableName(new string('a', 300)).Length);
        var many = Enumerable.Range(0, 200).Select(i => "App" + i).Append("app1").ToArray();
        Assert.Equal(4 + VoiceCommands.MaxApps * 3, VoiceCommands.Phrases("en", many).Count);
    }

    [Theory]
    [InlineData("Open google chrome", VoiceKind.OpenApp, @"C:\chrome.exe")]
    [InlineData("switch to Notepad.", VoiceKind.SwitchApp, @"C:\notepad.exe")]
    [InlineData("CLOSE   notepad", VoiceKind.CloseApp, @"C:\notepad.exe")]
    public void HeardAppCommandsMatch(string heard, VoiceKind kind, string target)
    {
        var command = VoiceCommands.Match(heard, "en-US", Apps)!;
        Assert.Equal(kind, command.Kind);
        Assert.Equal(target, command.Target);
    }

    [Theory]
    [InlineData("show desktop", VoiceKind.ShowDesktop)]
    [InlineData("volume up", VoiceKind.VolumeUp)]
    [InlineData("Volume Down", VoiceKind.VolumeDown)]
    [InlineData("search", VoiceKind.Search)]
    public void HeardSystemCommandsMatch(string heard, VoiceKind kind) => Assert.Equal(kind, VoiceCommands.Match(heard, "en", Apps)!.Kind);

    [Theory]
    [InlineData("open firefox")] [InlineData("")] [InlineData(null)] [InlineData("delete everything")] [InlineData("open")]
    public void AnythingElseIsIgnored(string? heard) => Assert.Null(VoiceCommands.Match(heard, "en", Apps));

    [Fact]
    public void TurkishPutsTheVerbLastAndArabicHasItsOwnWords()
    {
        Assert.Contains("Notepad aç", VoiceCommands.Phrases("tr-TR", ["Notepad"]));
        Assert.Equal(VoiceKind.CloseApp, VoiceCommands.Match("notepad kapat", "tr-TR", Apps)!.Kind);
        Assert.Contains("افتح Notepad", VoiceCommands.Phrases("ar-SA", ["Notepad"]));
        Assert.Equal(VoiceKind.ShowDesktop, VoiceCommands.Match("أظهر سطح المكتب", "ar", Apps)!.Kind);
        Assert.Null(VoiceCommands.Match("open notepad", "tr-TR", Apps));
    }

    [Fact]
    public void LanguagePickPrefersTheWantedThenEnglishThenAny()
    {
        Assert.Equal("ar-SA", VoiceCommands.PickLanguage("ar", ["en-US", "ar-SA"]));
        Assert.Equal("en-US", VoiceCommands.PickLanguage("tr-TR", ["de-DE", "en-US"]));
        Assert.Equal("de-DE", VoiceCommands.PickLanguage("tr-TR", ["de-DE"]));
        Assert.Null(VoiceCommands.PickLanguage("en", []));
    }

    [Fact]
    public void OffByDefault() => Assert.False(new Preferences().VoiceControl);
}
