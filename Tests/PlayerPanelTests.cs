using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

/// <summary>The controls in the music card and the island, on made-up players.</summary>
[Collection("UiText")]
public sealed class PlayerPanelTests
{
    private sealed class Nothing : ISleepTarget
    {
        public bool Followed => true;
        public void Fade(float share) { }
        public void Restore() { }
        public Task PauseAsync() => Task.CompletedTask;
        public void Dispose() { }
    }

    private static List<RadioButton> Chips(DependencyObject root)
    {
        var found = new List<RadioButton>();
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is RadioButton chip) found.Add(chip);
            else found.AddRange(Chips(child));
        }
        return found;
    }

    private static void Run(Action<PlayerPanel, PlayerChoice, SleepTimer, FakePlayers> body) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(Models.AppLanguage.English);
        var players = new FakePlayers();
        using var system = new FakeHooks();
        var choice = new PlayerChoice(players, system.Host, static action => action());
        using var timer = new SleepTimer(() => new Nothing(), () => new DateTimeOffset(2026, 12, 30, 23, 0, 0, TimeSpan.Zero));
        var panel = new PlayerPanel(choice, timer, players, id => id == "Spotify.exe" ? "Spotify" : "Chrome");
        try { body(panel, choice, timer, players); }
        finally
        {
            panel.Show(false);
            choice.Choose(null);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void ItIsEmptyAndWatchesNothingUntilShown() => Run((panel, choice, timer, players) =>
    {
        Assert.Empty(panel.Children);
        Assert.Equal(Visibility.Collapsed, panel.Visibility);
        choice.Choose("Chrome");
        choice.Choose(null);
        Assert.Empty(panel.Children);
        Assert.Equal(0, players.Watching);
        panel.Show(true);
        Assert.Equal(1, players.Watching);
        Assert.NotEmpty(panel.Children);
        panel.Show(false);
        Assert.Equal(0, players.Watching);
        Assert.Empty(panel.Children);
    });

    [Fact]
    public void ItListsThePlayersAndTheTimes_AndFollowsThemComingAndGoing() => Run((panel, choice, timer, players) =>
    {
        panel.Show(true);
        var chips = Chips(panel);
        Assert.Equal([UiText.Get("PlayerPickerAuto"), "Spotify", "Chrome", UiText.Get("SleepTimerOff"), .. SleepTimer.Minutes.Select(m => UiText.Format("SleepTimerMinutes", m))],
            chips.Select(c => ((TextBlock)c.Content).Text));
        Assert.All(chips, c => Assert.NotEqual("", AutomationProperties.GetName(c)));
        Assert.True(chips[0].IsChecked);
        Assert.True(chips[3].IsChecked);

        chips[2].IsChecked = true;
        Assert.Equal("Chrome", choice.Chosen);
        chips[5].IsChecked = true;
        Assert.Equal(TimeSpan.FromMinutes(30), timer.Length);
        Assert.NotNull(timer.Ends);
        Assert.True(chips[5].IsChecked);
        Assert.Contains(UiText.Format("SleepTimerPausesAt", "23:30"), Texts(panel));

        players.Open = ["Spotify.exe"];
        players.Changed!();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        chips = Chips(panel);
        Assert.Equal(7, chips.Count);
        Assert.Null(choice.Chosen);
        Assert.True(chips[0].IsChecked);

        timer.Cancel();
        Assert.True(Chips(panel)[2].IsChecked); // Off
        Assert.DoesNotContain(UiText.Format("SleepTimerPausesAt", "23:30"), Texts(panel));
    });

    private static IEnumerable<string> Texts(PlayerPanel panel) =>
        panel.Children.OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Text);

    [Fact]
    public void InTheIslandTheControlsTakeTheKeyboardOnlyWhenAsked() => Run((panel, choice, timer, players) =>
    {
        panel.Keyboard = false;
        panel.Show(true);
        Assert.All(Chips(panel), c => Assert.False(c.Focusable));
        panel.Keyboard = true;
        Assert.All(Chips(panel), c => Assert.True(c.Focusable));
    });

    /// <summary>Set DOCKHAVEN_PLAYER_PNG to a file (and DOCKHAVEN_PLAYER_LANG to tr or ar) to see it.</summary>
    [Fact]
    public void ARenderOfThePanel() => Run((panel, choice, timer, players) =>
    {
        if (Environment.GetEnvironmentVariable("DOCKHAVEN_PLAYER_PNG") is not { Length: > 0 } file) return;
        var code = Environment.GetEnvironmentVariable("DOCKHAVEN_PLAYER_LANG") ?? "en";
        // PendingTexts is a local helper that is not committed; with it the new texts are real before they reach UiText.
        Type.GetType("Dockhaven.Tests.PendingTexts")?.GetMethod("Use", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, [code]);
        panel.Show(true);
        timer.Start(TimeSpan.FromMinutes(45));
        var back = new Border
        {
            Child = panel, Width = 308, Padding = new Thickness(16), Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x2F, 0x52)),
            FlowDirection = UiText.Current.FlowDirection
        };
        back.Measure(new Size(308, double.PositiveInfinity));
        back.Arrange(new Rect(back.DesiredSize));
        back.UpdateLayout();
        var image = new RenderTargetBitmap((int)back.ActualWidth * 2, (int)back.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        image.Render(back);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var stream = System.IO.File.Create(file);
        png.Save(stream);
        UiText.Current.SetLanguage(Models.AppLanguage.English);
    });
}
