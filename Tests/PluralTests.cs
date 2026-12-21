using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class PluralRulesTests
{
    [Theory]
    [InlineData("en", 0, "other")]
    [InlineData("en", 1, "one")]
    [InlineData("en", 2, "other")]
    [InlineData("tr", 1, "one")]
    [InlineData("tr", 5, "other")]
    [InlineData("ja", 1, "other")]
    [InlineData("zh-TW", 1, "other")]
    [InlineData("ru", 1, "one")]
    [InlineData("ru", 21, "one")]
    [InlineData("ru", 11, "many")]
    [InlineData("ru", 2, "few")]
    [InlineData("ru", 24, "few")]
    [InlineData("ru", 12, "many")]
    [InlineData("ru", 5, "many")]
    [InlineData("ru", 0, "many")]
    [InlineData("pl", 1, "one")]
    [InlineData("pl", 22, "few")]
    [InlineData("pl", 12, "many")]
    [InlineData("pl", 5, "many")]
    [InlineData("cs", 3, "few")]
    [InlineData("cs", 5, "other")]
    [InlineData("hr", 21, "one")]
    [InlineData("sr-Latn", 3, "few")]
    [InlineData("sl", 101, "one")]
    [InlineData("sl", 102, "two")]
    [InlineData("sl", 103, "few")]
    [InlineData("sl", 5, "other")]
    [InlineData("lt", 21, "one")]
    [InlineData("lt", 15, "other")]
    [InlineData("lt", 3, "few")]
    [InlineData("ro", 0, "few")]
    [InlineData("ro", 1, "one")]
    [InlineData("ro", 19, "few")]
    [InlineData("ro", 20, "other")]
    [InlineData("ro", 101, "few")]
    [InlineData("ro", 120, "other")]
    [InlineData("vi", 0, "one")]
    [InlineData("vi", 1, "one")]
    [InlineData("vi", 2, "other")]
    [InlineData("he", 2, "two")]
    [InlineData("he", 3, "other")]
    [InlineData("ar", 0, "zero")]
    [InlineData("ar", 1, "one")]
    [InlineData("ar", 2, "two")]
    [InlineData("ar", 3, "few")]
    [InlineData("ar", 10, "few")]
    [InlineData("ar", 11, "many")]
    [InlineData("ar", 99, "many")]
    [InlineData("ar", 100, "other")]
    [InlineData("fr", 0, "one")]
    [InlineData("fr", 1, "one")]
    [InlineData("fr", 2, "other")]
    [InlineData("fr", 1000000, "many")]
    [InlineData("es", 0, "other")]
    [InlineData("hi", 0, "one")]
    [InlineData("fa", 0, "one")]
    [InlineData("bn", 1, "one")]
    public void Category(string code, long count, string expected) => Assert.Equal(expected, PluralRules.Category(code, count));

    [Fact]
    public void EveryCategoryReturnedIsListedForTheLanguage()
    {
        foreach (var code in new[] { "en", "tr", "ar", "ru", "uk", "pl", "cs", "sk", "hr", "sr", "sl", "lt", "ro", "he", "fr", "es", "it", "pt", "ja", "zh", "hi", "fa" })
        {
            var listed = PluralRules.Categories(code);
            Assert.Equal("other", listed[^1]);
            for (long n = 0; n < 1000; n++) Assert.Contains(PluralRules.Category(code, n), listed);
        }
    }
}

[Collection("UiText")]
public class UiTextPluralTests : IDisposable
{
    private readonly AppLanguage _before = UiText.Current.Language;

    public UiTextPluralTests() => Sta.Run(() => TestApplication.Ensure());

    public void Dispose() => UiText.Current.SetLanguage(_before);

    [Fact]
    public void EnglishOutputIsUnchanged()
    {
        UiText.Current.SetLanguage(AppLanguage.English);
        Assert.Equal("1 files", UiText.Plural("ShelfCount", 1));   // today's wording, kept on purpose (see the phase 4 report)
        Assert.Equal("3 files", UiText.Plural("ShelfCount", 3));
        Assert.Equal("Editing 12 files…", UiText.Plural("ClaudeEditingFiles", 12));
        Assert.Equal("5 hours", UiText.Plural("AiHoursWindow", 5));
        Assert.Equal("Reminds every 30 minutes", UiText.Plural("ReminderEvery", 30));
        Assert.Equal("Move 4 items to this folder?\nC:\\x", UiText.Plural("DockMoveConfirm", 4, "C:\\x"));
    }

    [Fact]
    public void TurkishAndArabicAreUnchanged()
    {
        UiText.Current.SetLanguage(AppLanguage.Turkish);
        Assert.Equal("3 dosya", UiText.Plural("ShelfCount", 3));
        UiText.Current.SetLanguage(AppLanguage.Arabic);
        Assert.Equal("عدد العناصر: 3", UiText.Plural("ShelfCount", 3));
        Assert.Equal("عدد العناصر: 1", UiText.Plural("ShelfCount", 1));
    }
}

[Collection("UiText")] // changes the process-wide language
public class LanguageRegistryTests
{
    public LanguageRegistryTests() => Sta.Run(() => TestApplication.Ensure());

    [Fact]
    public void EveryLanguageIsListedOnceWithAUniqueCode()
    {
        Assert.Equal(Enum.GetValues<AppLanguage>().Length, UiText.Languages.Count);
        Assert.Equal(UiText.Languages.Count, UiText.Languages.Values.Select(l => l.Code).Distinct().Count());
        Assert.All(UiText.Languages.Values, l => Assert.False(string.IsNullOrWhiteSpace(l.Name)));
    }

    [Fact]
    public void RightToLeftLanguagesAreExactlyArabicPersianUrduHebrew() =>
        Assert.Equal(new[] { AppLanguage.Arabic, AppLanguage.Persian, AppLanguage.Urdu, AppLanguage.Hebrew }.Order(), UiText.Languages.Where(l => l.Value.Rtl).Select(l => l.Key).Order());

    [Fact]
    public void OnlyEnglishIsBuiltInAndTheCulturesAreKept()
    {
        Assert.Equal("tr-TR", UiText.Languages[AppLanguage.Turkish].Culture);
        Assert.Equal("en-US", UiText.Languages[AppLanguage.English].Culture);
        Assert.Equal("ar-IQ", UiText.Languages[AppLanguage.Arabic].Culture);
        Assert.Equal(new[] { AppLanguage.English }, UiText.Languages.Where(l => !l.Value.HasFile).Select(l => l.Key));
    }

    [Fact]
    public void FlowDirectionAndContentLanguageComeFromTheLanguageLine()
    {
        var before = UiText.Current.Language;
        try
        {
            foreach (var (language, info) in UiText.Languages)
            {
                UiText.Current.SetLanguage(language);
                Assert.Equal(info.Rtl ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight, UiText.Current.FlowDirection);
                Assert.Equal(info.Culture, UiText.ContentLanguage.IetfLanguageTag, ignoreCase: true);
            }
        }
        finally { UiText.Current.SetLanguage(before); }
    }

    [Theory]
    [InlineData(AppLanguage.Turkish, "Ayarlar", System.Windows.FlowDirection.LeftToRight)]
    [InlineData(AppLanguage.Arabic, "الإعدادات", System.Windows.FlowDirection.RightToLeft)]
    [InlineData(AppLanguage.German, "Einstellungen", System.Windows.FlowDirection.LeftToRight)]
    public void AFirstLanguageSelectionLoadsTheSavedLanguagesFile(
        AppLanguage language, string settingsText, System.Windows.FlowDirection direction)
    {
        var fresh = new UiText();
        // A fresh instance already defaults to Turkish and must still load its file.
        fresh.SetLanguage(language);
        Assert.Equal(settingsText, fresh["Settings"]);
        Assert.Equal(direction, fresh.FlowDirection);
    }

    [Fact]
    public void TurkishAndArabicLoadFromTheirFiles()
    {
        var before = UiText.Current.Language;
        try
        {
            UiText.Current.SetLanguage(AppLanguage.English);
            UiText.Current.SetLanguage(AppLanguage.Turkish);
            Assert.Equal("Ayarlar", UiText.Get("Settings"));
            UiText.Current.SetLanguage(AppLanguage.Arabic);
            Assert.Equal("الإعدادات", UiText.Get("Settings"));
            Assert.Equal("الإعدادات", UiText.ArabicText("Settings"));
        }
        finally { UiText.Current.SetLanguage(before); }
    }

    [Fact]
    public void SavedLanguageNamesStillLoad()
    {
        // Settings stores the member name as text, so an existing settings file keeps working when members are added at the end.
        var options = new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        Assert.Equal(AppLanguage.Indonesian, System.Text.Json.JsonSerializer.Deserialize<AppLanguage>("\"Indonesian\"", options));
        Assert.Equal("\"Chinese\"", System.Text.Json.JsonSerializer.Serialize(AppLanguage.Chinese, options));
    }

    [Fact]
    public void EveryTranslatedLanguageHasItsFile()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        Assert.All(UiText.Translated.Values, l => Assert.True(File.Exists(Path.Combine(root!, "Assets", "Lang", l.Code + ".json")), l.Code));
    }
}
