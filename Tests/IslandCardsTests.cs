using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class IslandCardsTests
{
    private static void Run(Action body) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(Models.AppLanguage.English);
        try { body(); }
        finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
    });

    private static (LiveActivities Board, IslandCards Cards) Island()
    {
        var board = new LiveActivities();
        board.Turn(true);
        return (board, new IslandCards(board));
    }

    private static LiveActivity Card(string id, int priority = LiveActivities.RunningTimer, params LiveAction[] actions) =>
        new(id, "IconTimer", "Title " + id, priority) { Actions = actions };

    private static IEnumerable<T> All<T>(DependencyObject root) => ScreenReader.Walk(root).OfType<T>();

    private static string PeerName(UIElement element) => UIElementAutomationPeer.CreatePeerForElement(element).GetName();

    private static List<IslandCards.Card> Shown(IslandCards cards) => All<IslandCards.Card>(cards).ToList();

    private static List<string> Texts(DependencyObject root) => All<TextBlock>(root).Select(t => t.Text).ToList();

    [Fact]
    public void ThreeCardsShowThenThePlusAndNarratorReadsEach() => Run(() =>
    {
        var (board, cards) = Island();
        foreach (var id in new[] { "a", "b", "c", "d", "e" }) board.Show(Card(id));

        Assert.Equal(["Title a", "Title b", "Title c"], Shown(cards).Select(PeerName));
        Assert.Contains("+2", Texts(cards));
        board.Remove("a");
        board.Remove("b");
        Assert.Equal(["Title c", "Title d", "Title e"], Shown(cards).Select(PeerName));
        Assert.DoesNotContain(All<TextBlock>(cards), t => t.Text.StartsWith('+') && t.Visibility == Visibility.Visible);
    });

    [Fact]
    public void ThePlusIsAButtonThatListsEveryCard() => Run(() =>
    {
        var (board, cards) = Island();
        var runs = new List<string>();
        foreach (var id in new[] { "a", "b", "c", "d" }) board.Show(Card(id));
        board.Show(Card("paused", LiveActivities.PausedTimer, new LiveAction("Play", "GlyphPlay", () => runs.Add("play"))));
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        var more = All<Button>(cards).Single(b => PeerName(b) == UiText.Format("LiveActivitiesMore", 2));
        Assert.False(more.Focusable);
        cards.Keyboard = true;
        Assert.True(more.Focusable);
        cards.Open = true;

        Click(more);
        Assert.Equal(5, Shown(cards).Count);
        Assert.Equal(UiText.Get("LiveActivitiesFewer"), PeerName(more));
        var play = Assert.Single(All<Button>(Shown(cards)[4]));
        Assert.True(play.Focusable);
        Click(play);
        Assert.Equal(["play"], runs);

        Click(more);
        Assert.Equal(3, Shown(cards).Count);
        Click(more);
        cards.Open = false; // closing the panel folds the list again
        Assert.Equal(3, Shown(cards).Count);

        board.Remove("a");
        board.Remove("b");
        Assert.Equal(Visibility.Collapsed, more.Visibility);
    });

    [Fact]
    public void ACardWithAnEndReadsItsTimeLeft() => Run(() =>
    {
        var (board, cards) = Island();

        board.Show(Card("a") with { Ends = DateTimeOffset.Now.AddSeconds(90), Length = TimeSpan.FromSeconds(100) });

        var card = Assert.Single(Shown(cards));
        Assert.Matches("^Title a, 1:(30|29)$", PeerName(card));
    });

    [Fact]
    public void ChangedCardsKeepTheirViewAndButtonsSoTheFocusStays() => Run(() =>
    {
        var (board, cards) = Island();
        var runs = new List<string>();
        board.Show(Card("a", LiveActivities.RunningTimer, new LiveAction("Pause", "GlyphPause", () => runs.Add("pause"))));
        board.Show(Card("b"));
        var view = Shown(cards)[0];
        var button = Assert.Single(All<Button>(view));
        Assert.Equal("Pause", PeerName(button));

        board.Show(Card("a", LiveActivities.PausedTimer, new LiveAction("Play", "GlyphPlay", () => runs.Add("play"))));

        Assert.Same(view, Shown(cards)[1]); // it moved below the other card
        Assert.Same(button, Assert.Single(All<Button>(view)));
        Assert.Equal("Play", PeerName(button));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(["play"], runs);
    });

    [Fact]
    public void TheCardsTakeTheFocusOnlyWhileTheKeyboardIsInTheIsland() => Run(() =>
    {
        var (board, cards) = Island();
        board.Show(Card("a", LiveActivities.RunningTimer, new LiveAction("Pause", "GlyphPause", () => { })));
        var view = Shown(cards)[0];
        Assert.False(view.Focusable);
        Assert.False(Assert.Single(All<Button>(view)).Focusable);

        cards.Open = true;
        cards.Keyboard = true;
        board.Show(Card("b", LiveActivities.RunningTimer, new LiveAction("Pause", "GlyphPause", () => { })));

        Assert.All(Shown(cards), c => Assert.True(c.Focusable));
        Assert.All(All<Button>(cards), b => Assert.True(b.Focusable));
        cards.Keyboard = false;
        Assert.All(All<Button>(cards), b => Assert.False(b.Focusable));
    });

    [Fact]
    public void ChangesAreAnnouncedPolitely() => Run(() =>
    {
        var (board, cards) = Island();

        board.Show(Card("a"));
        var live = Assert.Single(All<TextBlock>(cards), t => AutomationProperties.GetLiveSetting(t) != AutomationLiveSetting.Off);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(live));
        Assert.Equal("Title a", live.Text);

        board.Remove("a");
        Assert.Equal(UiText.Format("LiveActivitiesEnded", "Title a"), live.Text);
    });

    [Fact]
    public void APausedTimerThatIsResetIsAnnouncedEndedByItsNameAlone() => Run(() =>
    {
        var board = new LiveActivities(TimerCards.Start);
        board.Turn(true);
        var cards = new IslandCards(board);
        try
        {
            var countdown = Countdowns.Get("said", TimeSpan.FromMinutes(5), () => { });
            countdown.Start();
            countdown.Pause();
            countdown.Reset();

            Assert.Equal(UiText.Format("LiveActivitiesEnded", UiText.Format("StopwatchCountdownLabel", 5)), LiveText(cards).Text);
        }
        finally { board.Turn(false); }
    });

    [Fact]
    public void ASecondCardWithTheSameTitleIsAnnouncedToo() => Run(() =>
    {
        var (board, cards) = Island();
        board.Show(Card("a"));
        var live = LiveText(cards);
        var said = new List<string>();
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).AddValueChanged(live, (_, _) => said.Add(live.Text));

        board.Show(Card("b") with { Title = "Title a" }); // two timers of the same length

        Assert.Equal("Title a", said.LastOrDefault());
    });

    private static void Focus(UIElement card, RoutedEvent change, IInputElement? from, IInputElement? to) =>
        card.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, from, to) { RoutedEvent = change });

    /// <summary>A screen reader reads a changed name of the focused element again, so it stays while only the time passes.</summary>
    [Fact]
    public void TheFocusedCardsNameDoesNotChangeWithTheTime() => Run(() =>
    {
        var (board, cards) = Island();
        var card = Card("a") with { Ends = DateTimeOffset.Now.AddSeconds(90) };
        board.Show(card);
        var view = Assert.Single(Shown(cards));
        Focus(view, Keyboard.GotKeyboardFocusEvent, null, view);

        board.Show(card with { Ends = DateTimeOffset.Now.AddSeconds(30) });
        Assert.Matches("^Title a, 1:(30|29)$", PeerName(view));
        Assert.Contains(Texts(view), t => t is "0:30" or "0:29");

        board.Show(card with { Title = "New", Ends = DateTimeOffset.Now.AddSeconds(20) });
        Assert.Matches("^New, 0:(20|19)$", PeerName(view));

        board.Show(card with { Title = "New", Ends = DateTimeOffset.Now.AddSeconds(10) });
        Focus(view, Keyboard.LostKeyboardFocusEvent, view, null);
        Assert.Matches("^New, 0:(10|09)$", PeerName(view));
    });

    [Theory]
    [InlineData(true)] // under a full-screen app
    [InlineData(false)] // locked, or the display off
    public void CardsNobodyCanSeeAreLeftAloneAndAreRightAtTheNextLook(bool hidden) => Run(() =>
    {
        var (board, cards) = Island();
        var paused = false;
        cards.Paused = () => paused;
        board.Show(Card("a"));
        var live = LiveText(cards);
        if (hidden) cards.Hidden = true;
        else paused = true;

        board.Remove("a");
        board.Show(Card("b"));
        cards.Tick();
        Assert.Equal(["Title a"], Shown(cards).Select(PeerName));
        Assert.Equal("Title a", live.Text);

        cards.Hidden = paused = false;
        cards.Tick();
        Assert.Equal(["Title b"], Shown(cards).Select(PeerName));
        Assert.Contains(UiText.Format("LiveActivitiesEnded", "Title a"), live.Text); // what ended meanwhile is still said
    });

    [Fact]
    public void ACardThatCannotBeDrawnIsLoggedWithoutItsTextsAndTheOthersShow() => Run(() =>
    {
        var (board, cards) = Island();

        board.Show(Card("broken-card", 90) with { Icon = "IconThatIsNotThere", Title = "private words" });
        board.Show(Card("fine"));

        Assert.Equal(["Title fine"], Shown(cards).Select(PeerName));
        var log = File.ReadAllText(Path.Combine(Dockhaven.App.DataDirectory, "app.log"));
        Assert.Contains("broken-card", log);
        Assert.DoesNotContain("private words", log);
    });

    private static TextBlock LiveText(IslandCards cards) =>
        Assert.Single(All<TextBlock>(cards), t => AutomationProperties.GetLiveSetting(t) != AutomationLiveSetting.Off);

    /// <summary>Set DOCKHAVEN_CARDS_PNG to a file to see them.</summary>
    [Fact]
    public void TheCardsFitThePill() => Run(() =>
    {
        var (board, cards) = Island();
        var actions = new[] { new LiveAction("Start / pause", "GlyphPause", () => { }), new LiveAction("Reset", "IconRotate", () => { }) };
        board.Show(Card("focus", 60, actions) with { Title = "Focusing", Ends = DateTimeOffset.Now.AddMinutes(20), Length = TimeSpan.FromMinutes(25) });
        board.Show(Card("tea", 50, actions) with { Title = "Timer · 5 min", Ends = DateTimeOffset.Now.AddSeconds(100), Length = TimeSpan.FromMinutes(5) });
        board.Show(Card("old", 20, actions) with { Title = "Timer · 45 min paused, 1:02:03 left, and a very long rest of a title", Progress = 0.4 });
        board.Show(Card("more", 10));
        cards.Open = true;
        var pill = new Border { Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0E)), Padding = new Thickness(18, 7, 18, 7), Child = cards };

        void Layout()
        {
            pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            pill.Arrange(new Rect(pill.DesiredSize));
            pill.UpdateLayout();
        }
        Layout();
        cards.Tick();
        Layout();

        Assert.InRange(pill.ActualWidth, 200, 376);
        if (Environment.GetEnvironmentVariable("DOCKHAVEN_CARDS_PNG") is not { Length: > 0 } path) return;
        var bitmap = new RenderTargetBitmap((int)pill.ActualWidth * 2, (int)pill.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(pill);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    });
}
