using System.Globalization;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class WindowsCommandsTests : IDisposable
{
    private readonly AppLanguage _before = UiText.Current.Language;
    public void Dispose() => UiText.Current.SetLanguage(_before);

    private static SystemCommandId? First(string query, AppLanguage language, bool hibernate = true)
    {
        UiText.Current.SetLanguage(language);
        var compare = CultureInfo.GetCultureInfo(UiText.ContentLanguage.IetfLanguageTag).CompareInfo;
        return WindowsCommands.Find(query, compare, WindowsCommands.Available(hibernate)).OrderBy(m => m.Rank).ThenBy(m => m.Title.Length)
            .Select(m => (SystemCommandId?)m.Command.Id).FirstOrDefault();
    }

    [Fact]
    public void OnlyTheCommandsThatCloseWorkOrDeleteAskFirst() =>
        Assert.Equal([SystemCommandId.SignOut, SystemCommandId.Restart, SystemCommandId.Shutdown, SystemCommandId.EmptyRecycleBin],
            WindowsCommands.All.Where(c => c.NeedsConfirmation).Select(c => c.Id).ToArray());

    [Fact]
    public void TheStartMenuPowerButtonOffersExactlyFourInThisOrder() =>
        Assert.Equal([SystemCommandId.SignOut, SystemCommandId.Sleep, SystemCommandId.Restart, SystemCommandId.Shutdown],
            WindowsCommands.PowerMenu.Select(entry => entry.Id).ToArray());

    [Fact]
    public void ShutdownWidgetIsAvailableAndHiddenByDefault()
    {
        Assert.Contains(WidgetIds.Shutdown, WidgetSettings.Default.EffectiveOrder);
        Assert.DoesNotContain(WidgetIds.Shutdown, WidgetSettings.Default.VisibleWidgets);
    }

    [Fact]
    public void HibernateIsOfferedOnlyWhenWindowsHasIt()
    {
        Assert.Contains(WindowsCommands.Available(true), c => c.Id == SystemCommandId.Hibernate);
        Assert.DoesNotContain(WindowsCommands.Available(false), c => c.Id == SystemCommandId.Hibernate);
        Assert.Null(First("hibernate", AppLanguage.English, hibernate: false));
    }

    [Theory]
    [InlineData("lock", SystemCommandId.Lock)]
    [InlineData("sleep", SystemCommandId.Sleep)]
    [InlineData("sign out", SystemCommandId.SignOut)]
    [InlineData("log off", SystemCommandId.SignOut)]
    [InlineData("restart", SystemCommandId.Restart)]
    [InlineData("reboot", SystemCommandId.Restart)]
    [InlineData("shut down", SystemCommandId.Shutdown)]
    [InlineData("shutdown", SystemCommandId.Shutdown)]
    [InlineData("empty recycle bin", SystemCommandId.EmptyRecycleBin)]
    public void EnglishNamesAndAliasesFindTheCommand(string query, SystemCommandId expected) => Assert.Equal(expected, First(query, AppLanguage.English));

    [Theory]
    [InlineData("إعادة التشغيل", SystemCommandId.Restart)]
    [InlineData("اعادة التشغيل", SystemCommandId.Restart)]   // typed without the hamza
    [InlineData("إيقاف التشغيل", SystemCommandId.Shutdown)]
    [InlineData("تسجيل الخروج", SystemCommandId.SignOut)]
    [InlineData("إفراغ سلة المحذوفات", SystemCommandId.EmptyRecycleBin)]
    public void ArabicFindsTheCommand(string query, SystemCommandId expected) => Assert.Equal(expected, First(query, AppLanguage.Arabic));

    [Theory]
    [InlineData("Yeniden başlat", SystemCommandId.Restart)]
    [InlineData("Oturumu kapat", SystemCommandId.SignOut)]
    [InlineData("Bilgisayarı kapat", SystemCommandId.Shutdown)]
    public void TurkishFindsTheCommand(string query, SystemCommandId expected) => Assert.Equal(expected, First(query, AppLanguage.Turkish));

    [Fact]
    public void ANearMissOrOneLetterFindsNothingSoNothingRunsByAccident()
    {
        Assert.Null(First("r", AppLanguage.English));
        Assert.Null(First("xyzzy", AppLanguage.English));
        Assert.Null(First("--", AppLanguage.English));
    }

    [Theory]
    [InlineData(SystemCommandId.SignOut, "/l")]
    [InlineData(SystemCommandId.Restart, "/r /t 0")]
    [InlineData(SystemCommandId.Shutdown, "/s /t 0")]
    public void ShutdownExeGetsFixedArguments(SystemCommandId id, string arguments) => Assert.Equal(arguments, WindowsCommands.ShutdownArguments(id));

    [Fact]
    public void OtherCommandsDoNotUseShutdownExe()
    {
        Assert.Null(WindowsCommands.ShutdownArguments(SystemCommandId.Lock));
        Assert.Null(WindowsCommands.ShutdownArguments(SystemCommandId.EmptyRecycleBin));
    }

    [Fact]
    public void EveryCommandHasANameAndAQuestionInThreeLanguages()
    {
        foreach (var language in new[] { AppLanguage.English, AppLanguage.Turkish, AppLanguage.Arabic })
        {
            UiText.Current.SetLanguage(language);
            foreach (var command in WindowsCommands.All)
            {
                Assert.DoesNotContain("SysCmd", command.Name);
                Assert.DoesNotContain("SysCmd", command.Question);
            }
        }
    }

    [Fact]
    public void CommandResultsCarryAPrefixedTargetAndAreNeverPinnable()
    {
        UiText.Current.SetLanguage(AppLanguage.English);
        var hit = QuickSearchActions.Find("restart", CultureInfo.InvariantCulture.CompareInfo).OrderBy(m => m.Rank).First();
        Assert.Equal(QuickSearchActions.CommandPrefix + "Restart", hit.Action.Target);
        Assert.False(SettingsCatalog.IsKnownTarget(hit.Action.Target));
        Assert.False(ShortcutPolicy.Allowed(hit.Action.Target));
    }
}
