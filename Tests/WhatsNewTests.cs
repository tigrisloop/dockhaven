using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Services;
using Page = Dockhaven.Services.WhatsNew.Page;

namespace Dockhaven.Tests;

[Collection("UiText")] // builds windows and compares texts
public sealed class WhatsNewTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("dh-whatsnew-").FullName;
    private string Seen => Path.Combine(_data, WhatsNew.FileName);
    private static readonly Version Current = WhatsNew.Highlights;

    public void Dispose() => Directory.Delete(_data, true);

    private void Settings() => File.WriteAllText(Path.Combine(_data, "feature-settings.json"), "{}");

    [Theory]
    [InlineData(null, false, Page.Tour)]        // a new user
    [InlineData(null, true, Page.News)]         // an update from a version that did not write it yet
    [InlineData("tour", true, Page.Tour)]       // a new user who has not closed the tour
    [InlineData("1.0.0", true, Page.News)]      // an update
    [InlineData("same", true, Page.None)]
    [InlineData("99.0.0", true, Page.None)]     // an older version after a downgrade
    [InlineData("junk", true, Page.None)]
    [InlineData("", true, Page.None)]
    public void WhoSeesWhat(string? seen, bool savedSettings, object page) =>
        Assert.Equal((Page)page, WhatsNew.Pick(seen == "same" ? WhatsNew.Highlights.ToString(3) : seen, savedSettings));

    [Fact]
    public void ANewUserStaysNewAfterSettingsAreSavedAndTheClosedTourNeverReturns()
    {
        Assert.Equal(Page.Tour, WhatsNew.Check(_data));
        Settings();
        Assert.Equal(Page.Tour, WhatsNew.Check(_data));
        WhatsNew.Remember(_data, Page.Tour, Current);
        Assert.Equal(Page.None, WhatsNew.Check(_data));
    }

    [Fact]
    public void AnUpdateShowsThePageUntilItIsClosed()
    {
        Settings();
        Assert.Equal(Page.News, WhatsNew.Check(_data));
        Assert.Equal(Page.News, WhatsNew.Check(_data));
        WhatsNew.Remember(_data, Page.News, Current);
        Assert.Equal(Page.None, WhatsNew.Check(_data));
    }

    [Fact]
    public void ASettingsFileThatCannotBeReadStillMeansAnUpdate()
    {
        var path = Path.Combine(_data, "settings.json");
        File.WriteAllText(path, "{ broken");
        using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(Page.News, WhatsNew.Check(_data));
    }

    [Fact]
    public void AStateThatCannotBeReadShowsNothing()
    {
        Settings();
        File.WriteAllText(Seen, "1.0.0");
        using var locked = new FileStream(Seen, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(Page.None, WhatsNew.Check(_data));
    }

    [Fact]
    public void ReadingThePageFromAboutKeepsTheTourAndADowngradeKeepsTheNewerVersion()
    {
        WhatsNew.Check(_data);
        WhatsNew.Remember(_data, Page.News, Current);
        Assert.Equal(Page.Tour, WhatsNew.Check(_data));

        File.WriteAllText(Seen, "99.0.0");
        WhatsNew.Remember(_data, Page.News, Current);
        Assert.Equal("99.0.0", File.ReadAllText(Seen));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1.0.0")]
    public void TakingTheTourFromAboutKeepsAnUnseenWhatsNew(string? seen)
    {
        Settings();
        if (seen is not null) File.WriteAllText(Seen, seen);
        Assert.True(WhatsNew.Remember(_data, Page.Tour, Current));
        Assert.Equal(Page.News, WhatsNew.Check(_data));
    }

    /// <summary>Stored as it opens, so a dock that ends with the window open has shown it.</summary>
    [Fact]
    public void AWindowIsStoredBeforeItShows()
    {
        Settings();
        string? storedWhenShown = null;
        WhatsNew.Open(_data, Page.News, Current, byItself: true, () => storedWhenShown = File.ReadAllText(Seen));
        Assert.Equal(Current.ToString(3), storedWhenShown);
        Assert.Equal(Page.None, WhatsNew.Check(_data));
    }

    [Fact]
    public void AWindowThatCannotBeStoredDoesNotComeByItselfButOpensFromAbout()
    {
        Settings();
        File.WriteAllText(Seen, "1.0.0");
        using var readOnly = new FileStream(Seen, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.Equal(Page.News, WhatsNew.Check(_data));
        var shown = 0;
        WhatsNew.Open(_data, Page.News, Current, byItself: true, () => shown++);
        Assert.Equal(0, shown);
        WhatsNew.Open(_data, Page.News, Current, byItself: false, () => shown++);
        Assert.Equal(1, shown);
    }

    [Fact]
    public void TheStateStaysOutOfBackups() => Assert.DoesNotContain(WhatsNew.FileName, SettingsBackup.Files);

    [Fact]
    public void TheWindowWaitsWhileThePcIsBusyAndShowsOnce()
    {
        var shown = new List<Page>();
        var busy = true;
        Assert.False(WhatsNew.Offer(() => Page.News, () => busy, shown.Add));
        Assert.Empty(shown);
        busy = false;
        Assert.True(WhatsNew.Offer(() => Page.News, () => busy, shown.Add));
        Assert.Equal(Page.News, Assert.Single(shown));
        Assert.True(WhatsNew.Offer(() => Page.None, () => true, shown.Add)); // closed from About meanwhile: stop waiting
        Assert.Single(shown);
    }

    private static string Source(string file)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        return File.ReadAllText(Path.Combine(root!, file));
    }

    /// <summary>The start-up cannot be run in a test, so its source is read, as FirstRunTests does.</summary>
    [Fact]
    public void TheStartDecidesBeforeAnythingSavesAndShowsAfterTheQuestions()
    {
        var source = Source("App.xaml.cs");
        var decide = source.IndexOf("WhatsNew.Check(", StringComparison.Ordinal);
        var firstRun = source.IndexOf("CompleteFirstInstall(", StringComparison.Ordinal);
        var ramadan = source.IndexOf("RamadanHost.AskOncePerRamadan(", StringComparison.Ordinal);
        var show = source.IndexOf("StartWhatsNew(", StringComparison.Ordinal);
        Assert.True(decide > 0 && decide < firstRun, "decide before the first-run answer is saved");
        Assert.True(show > ramadan, "start waiting after the other questions are set up");
    }

    [Fact]
    public void BothCanBeOpenedAgainFromAbout() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        Assert.Equal([UiText.Get("WhatsNew_Open"), UiText.Get("WhatsNew_Tour")],
            SettingsWindow.WelcomeButtons().Children.OfType<Button>().Select(AutomationProperties.GetName));
        Assert.Contains("AboutPanel.Children.Add(WelcomeButtons())", Source("SettingsWindow.DockFeatures.cs"));
    });

    [Fact]
    public void TheHighlightsAreFewAndOpenPlacesThatExist()
    {
        Assert.InRange(WhatsNewWindow.Highlights.Length, 1, 6);
        foreach (var (key, place) in WhatsNewWindow.Highlights)
        {
            Assert.StartsWith("WhatsNew_", key);
            Assert.NotNull(FeaturePages.ById(place)?.Builder);
            Assert.DoesNotContain(place, new[] { "FocusGuard", "Presenter" });
        }
        foreach (var place in TourWindow.Steps.Select(step => step.Place).Where(place => place is not null))
            Assert.NotNull(FeaturePages.ById(place)?.Builder);
    }

    [Fact]
    public void ThePageHasNamedButtonsThatOpenThePlaceAndAnEscapeButton() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var opened = new List<string>();
        var window = new WhatsNewWindow(opened.Add);
        var buttons = Buttons(window);
        Assert.All(buttons, button => Assert.NotEqual("", AutomationProperties.GetName(button)));
        var places = buttons.Where(button => button.Tag is string).ToList();
        Assert.Equal(WhatsNewWindow.Highlights.Length, places.Count);
        Assert.Equal(places.Count, places.Select(AutomationProperties.GetName).Distinct().Count());
        Click(places[0]);
        Assert.Equal(WhatsNewWindow.Highlights[0].Place, Assert.Single(opened));
        var close = Assert.Single(buttons, button => button.IsCancel);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        Click(close);
        Assert.True(closed);
    });

    [Fact]
    public void TheTourStepsForwardAndBackAndOnlyShows() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var opened = new List<string>();
        var window = new TourWindow(opened.Add);
        Assert.Equal(Visibility.Hidden, window.Back.Visibility);
        Assert.Equal(TourWindow.Steps[0].Title, window.Shown);
        for (var step = 1; step < TourWindow.Steps.Length; step++)
        {
            Click(window.Next);
            Assert.Equal(TourWindow.Steps[step].Title, window.Shown);
            // Narrator reads it with the focused button, also on the first step, where nothing has changed yet.
            Assert.Contains(TourWindow.Steps[step].Text, AutomationProperties.GetHelpText(window.Next));
        }
        Assert.Equal(UiText.Get("EditDone"), window.Next.Content);
        Click(window.Back);
        Assert.Equal(TourWindow.Steps[^2].Title, window.Shown);
        Assert.Equal(UiText.Get("DeskNext"), window.Next.Content);
        Assert.Empty(opened);
        Assert.Single(Buttons(window), button => button.IsCancel);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        Click(window.Next);
        Click(window.Next);
        Assert.True(closed);
    });

    [Fact]
    public void BothWindowsFollowRightToLeft() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var before = UiText.Current.Language;
        try
        {
            UiText.Current.SetLanguage(Models.AppLanguage.Arabic);
            Assert.Equal(FlowDirection.RightToLeft, new WhatsNewWindow(_ => { }).FlowDirection);
            Assert.Equal(FlowDirection.RightToLeft, new TourWindow(_ => { }).FlowDirection);
        }
        finally { UiText.Current.SetLanguage(before); }
    });

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static List<Button> Buttons(DependencyObject root)
    {
        var found = new List<Button>();
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Button button) found.Add(button);
            found.AddRange(Buttons(child));
        }
        return found;
    }
}
