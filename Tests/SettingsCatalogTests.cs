using System.Globalization;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class SettingsCatalogTests : IDisposable
{
    // The language files are read through the application; without this the class fails when it runs alone.
    public SettingsCatalogTests() => TestApplication.Ensure();

    private readonly AppLanguage _before = UiText.Current.Language;
    public void Dispose() => UiText.Current.SetLanguage(_before);

    private static SettingsItem? First(string query, AppLanguage language)
    {
        UiText.Current.SetLanguage(language);
        var compare = CultureInfo.GetCultureInfo(UiText.ContentLanguage.IetfLanguageTag).CompareInfo;
        return SettingsCatalog.Find(query, compare, SettingsCatalog.All)
            .OrderBy(m => m.Rank).ThenBy(m => m.Title.Length).Select(m => m.Item).FirstOrDefault();
    }

    [Fact]
    public void NoDuplicateIdsOrTargets()
    {
        Assert.Equal(SettingsCatalog.All.Length, SettingsCatalog.All.Select(i => i.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(SettingsCatalog.All.Length, SettingsCatalog.All.Select(i => i.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void EveryItemHasATargetIconAliasesAndNamesInThreeLanguages()
    {
        foreach (var language in new[] { AppLanguage.English, AppLanguage.Turkish, AppLanguage.Arabic })
        {
            UiText.Current.SetLanguage(language);
            foreach (var item in SettingsCatalog.All)
            {
                Assert.False(string.IsNullOrWhiteSpace(item.Target), item.Id);
                Assert.False(string.IsNullOrWhiteSpace(item.Icon), item.Id);
                Assert.False(string.IsNullOrWhiteSpace(item.Aliases), item.Id);
                var name = item.Name;
                Assert.False(string.IsNullOrWhiteSpace(name) || name == "SetItem_" + item.Id, $"{item.Id} has no {language} name");
            }
        }
    }

    [Fact]
    public void EveryTargetIsAllowedAsAShortcutSoItCanBePinned()
    {
        foreach (var item in SettingsCatalog.All)
        {
            Assert.True(SettingsCatalog.IsKnownTarget(item.Target), item.Id);
            Assert.True(QuickSearchActions.IsKnownTarget(item.Target), item.Id);
            Assert.True(ShortcutPolicy.Allowed(item.Target), item.Id);
        }
        Assert.False(SettingsCatalog.IsKnownTarget("ms-settings:unlisted"));
        Assert.False(ShortcutPolicy.Allowed(@"C:\Windows\System32\evil.cpl"));
    }

    [Fact]
    public void WindowsTenAndElevenSeeOnlyThePagesTheyHave()
    {
        var windows10 = SettingsCatalog.Available(19041, _ => true).Select(i => i.Id).ToHashSet();
        var windows11 = SettingsCatalog.Available(22631, _ => true).Select(i => i.Id).ToHashSet();
        Assert.DoesNotContain("volume_mixer", windows10);
        Assert.Contains("volume_mixer", windows11);
        Assert.DoesNotContain("text_input", windows10);
        Assert.Contains("text_input", windows11);
        Assert.Contains("display", windows10);
        Assert.True(windows11.IsSupersetOf(windows10));
    }

    [Fact]
    public void ToolsThatAreNotInstalledAreLeftOut()
    {
        var ids = SettingsCatalog.Available(22631, path => !path.EndsWith("gpedit.msc", StringComparison.OrdinalIgnoreCase)).Select(i => i.Id).ToHashSet();
        Assert.DoesNotContain("group_policy", ids);
        Assert.Contains("device_manager", ids);
        Assert.Contains("display", ids); // ms-settings pages are not files, so they never depend on the file check
    }

    [Theory]
    [InlineData("power options", "power_options")]
    [InlineData("mouse", "mouse")]
    [InlineData("programs and features", "programs")]
    [InlineData("environment variables", "environment_variables")]
    [InlineData("region", "region")]
    [InlineData("default apps", "default_apps")]
    [InlineData("device manager", "device_manager")]
    [InlineData("display settings", "display")]
    [InlineData("network", "network")]
    [InlineData("wifi", "wifi")]
    [InlineData("settings", "settings")]
    public void EnglishSearchFindsTheRightPage(string query, string id) => Assert.Equal(id, First(query, AppLanguage.English)?.Id);

    [Theory]
    [InlineData("الشاشة", "display")]
    [InlineData("ادارة الاجهزة", "device_manager")]   // typed without the hamza and the alef variants
    [InlineData("إدارة الأجهزة", "device_manager")]
    [InlineData("خيارات الطاقة", "power_options")]
    [InlineData("التطبيقات الافتراضية", "default_apps")]
    [InlineData("متغيرات البيئة", "environment_variables")]
    [InlineData("لوحة التحكم", "control_panel")]
    public void ArabicSearchFindsTheArabicNames(string query, string id) => Assert.Equal(id, First(query, AppLanguage.Arabic)?.Id);

    [Theory]
    [InlineData("Güç Seçenekleri", "power_options")]
    [InlineData("AYGIT YÖNETİCİSİ", "device_manager")]
    [InlineData("ortam değişkenleri", "environment_variables")]
    public void TurkishSearchFindsTheTurkishNames(string query, string id) => Assert.Equal(id, First(query, AppLanguage.Turkish)?.Id);

    [Fact]
    public void ShortOrSymbolOnlyQueriesFindNothing()
    {
        Assert.Empty(SettingsCatalog.Find("a", CultureInfo.InvariantCulture.CompareInfo, SettingsCatalog.All));
        Assert.Empty(SettingsCatalog.Find("--", CultureInfo.InvariantCulture.CompareInfo, SettingsCatalog.All));
        Assert.Empty(SettingsCatalog.Find("devmgmt.msc & cmd.exe", CultureInfo.InvariantCulture.CompareInfo, SettingsCatalog.All));
    }

    [Fact]
    public void UppercaseDisplayFindsTheDisplayPageFirstInTurkishToo()
    {
        // Found by the desktop suite: "display" was only a prefix of three aliases (display language, color management), so the shortest title won.
        var compare = System.Globalization.CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
        var first = SettingsCatalog.Find("DISPLAY", compare).OrderBy(m => m.Rank).ThenBy(m => m.Title.Length).First();
        Assert.Equal("ms-settings:display", first.Item.Target);
    }
}
