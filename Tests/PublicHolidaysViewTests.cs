using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.DesktopWidgets;
using Dockhaven.DesktopWidgets.Kinds;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Both calendars mark a holiday of the one service. "ZZ" is no country, so no other test and no network is involved.</summary>
[Collection("UiText")]
public class PublicHolidaysViewTests
{
    private const string Name = "Test Holiday";
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static void CacheToday(string country = "ZZ")
    {
        var folder = Directory.CreateDirectory(Path.Combine(DataFolder.Root, "holidays"));
        var today = DateOnly.FromDateTime(DateTime.Today);
        File.WriteAllText(Path.Combine(folder.FullName, $"{country}-{today.Year}.json"),
            JsonSerializer.Serialize(new PublicHolidays.Saved(DateTime.Now, [new(today, Name)])));
    }

    private static IEnumerable<FrameworkElement> Tree(object node)
    {
        if (node is not DependencyObject parent) yield break;
        if (parent is FrameworkElement element) yield return element;
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
            foreach (var inner in Tree(child)) yield return inner;
    }

    private static bool Says(FrameworkElement element) =>
        AutomationProperties.GetName(element).Contains(Name, StringComparison.Ordinal)
        || element is TextBlock text && text.Text.Contains(Name, StringComparison.Ordinal);

    [Fact]
    public void TheClockCardMarksTheDayAndNamesIt() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        CacheToday();
        foreach (var (country, marked) in new (string?, bool)[] { ("ZZ", true), (null, false) })
        {
            var clock = new ClockWidget();
            clock.ApplySettings(new WidgetSettings(HolidayCountry: country));
            var today = DateTime.Today;
            typeof(ClockWidget).GetField("_visibleMonth", Hidden)!.SetValue(clock, new DateTime(today.Year, today.Month, 1));
            typeof(ClockWidget).GetField("_selectedDay", Hidden)!.SetValue(clock, today);
            typeof(ClockWidget).GetMethod("BuildPopup", Hidden)!.Invoke(clock, null);
            var popup = typeof(ClockWidget).GetField("_popup", Hidden)!.GetValue(clock)!;
            var card = typeof(WidgetPopup).GetField("_content", Hidden)!.GetValue(popup)!;

            var found = Tree(card).Where(Says).ToList();
            if (!marked) Assert.Empty(found);
            else
            {
                Assert.Contains(found, e => e is Button);      // the day in the month
                Assert.Contains(found, e => e is TextBlock);   // the row in the day's list
            }
        }
    });

    private sealed class Host(DeskSize size) : IDeskHost
    {
        public DeskItem Item { get; } = new() { Kind = "calendar", Size = size };
        public bool IsLive => true;
        public void Save() { }
        public void Rebuild() { }
        public void FocusInput(IInputElement element) { }
    }

    [Theory]
    [InlineData(DeskSize.Strip)]
    [InlineData(DeskSize.Small)]
    [InlineData(DeskSize.Medium)]
    [InlineData(DeskSize.Tall)]
    [InlineData(DeskSize.Large)]
    public void EverySizeOfTheDesktopCalendarNamesTodaysHoliday(DeskSize size) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        CacheToday();
        var settings = Desk.Settings;
        try
        {
            Desk.Settings = () => new WidgetSettings(HolidayCountry: "ZZ");
            var widget = new CalendarDeskWidget { Host = new Host(size) };
            Assert.Contains(Tree(widget.Build()), Says);
            Desk.Settings = () => new WidgetSettings();
            widget = new CalendarDeskWidget { Host = new Host(size) };
            Assert.DoesNotContain(Tree(widget.Build()), Says);
        }
        finally { Desk.Settings = settings; }
    });

    [Fact]
    public void TheSettingsPickerStartsOffAndHandsOverTheCode() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        Assert.NotNull(FeaturePages.ById("Holidays")!.Builder);
        var chosen = new List<string>();
        var picker = SettingsWindow.HolidayPicker(null, chosen.Add);
        Assert.Equal("", picker.Box.SelectedValue);
        Assert.NotEmpty(AutomationProperties.GetName(picker.Box));
        picker.Box.SelectedValue = "IQ";
        picker.Flush();
        picker.Box.SelectedValue = "";
        picker.Flush();
        picker.Flush(); // nothing is waiting any more
        Assert.Equal(["IQ", ""], chosen);
        Assert.Equal("TR", SettingsWindow.HolidayPicker("tr", chosen.Add).Box.SelectedValue);
    });

    /// <summary>Arrow keys and the mouse wheel change a closed list at every step: only where it comes to rest is saved and asked for.</summary>
    [Fact]
    public void SeveralQuickSelectionsHandOverOnlyTheLast() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var chosen = new List<string>();
        var picker = SettingsWindow.HolidayPicker(null, chosen.Add);
        foreach (var code in new[] { "DE", "TR", "IQ" }) picker.Box.SelectedValue = code;
        Assert.Empty(chosen);

        // This thread's own dispatcher, not the one of the app.
        var end = DateTime.UtcNow.AddSeconds(10);
        var frame = new DispatcherFrame();
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        watch.Tick += (_, _) => frame.Continue = chosen.Count == 0 && DateTime.UtcNow < end;
        watch.Start();
        Dispatcher.PushFrame(frame);
        watch.Stop();
        Assert.Equal(["IQ"], chosen);
    });

    /// <summary>A change from elsewhere sets the list again. It is not a choice, and it does not undo one that is waiting.</summary>
    [Fact]
    public void ShowingTheSavedCountryIsNotAChoice() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var chosen = new List<string>();
        var picker = SettingsWindow.HolidayPicker(null, chosen.Add);
        picker.Show("TR");
        picker.Flush();
        Assert.Empty(chosen);
        Assert.Equal("TR", picker.Box.SelectedValue);

        picker.Box.SelectedValue = "IQ";
        picker.Show("TR");
        picker.Flush();
        Assert.Equal(["IQ"], chosen);
        Assert.Equal("IQ", picker.Box.SelectedValue);
    });

    [Fact]
    public void AWaitingChoiceIsSavedWhenSettingsCloses() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        CacheToday("TR"); // so that the status line has its list and asks nobody
        var folder = Directory.CreateTempSubdirectory("dockhaven-holiday-close-");
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            // Only the panel's builder is run: the whole window cannot load its pictures inside the test host.
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            typeof(SettingsWindow).GetField("_preferences", Hidden)!.SetValue(window, preferences);
            typeof(SettingsWindow).GetField("_featureRefreshes", Hidden)!.SetValue(window, new List<Action>());
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildHolidaysPanel", Hidden)!.Invoke(window, [panel]);
            panel.Children.OfType<ComboBox>().Single().SelectedValue = "TR";
            Assert.Null(preferences.Current.WidgetOptions.HolidayCountry);

            typeof(Window).GetMethod("OnClosed", Hidden)!.Invoke(window, [EventArgs.Empty]);
            Assert.Equal("TR", preferences.Current.WidgetOptions.HolidayCountry);
        }
        finally
        {
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void TheStatusLineIsSpokenWhenItsTextChanges() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var status = SettingsWindow.HolidayStatus();
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(status));
        Assert.True(SettingsWindow.Say(status, "3"));
        Assert.False(SettingsWindow.Say(status, "3"));
        Assert.True(SettingsWindow.Say(status, "4"));
    });

    /// <summary>The ring is the only mark of a holiday in the month, so it needs 3:1 against the day's tile in every look (WCAG 1.4.11).</summary>
    [Fact]
    public void TheHolidayRingStandsOutInEveryLook() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        ResourceDictionary Palette(AppTheme theme) => new() { Source = new Uri($"/Dockhaven;component/Design/Palettes/{theme}.xaml", UriKind.Relative) };
        var looks = new List<(string Name, AppTheme Theme, Color[] Card, Color Tile)>();
        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        {
            var palette = Palette(theme);
            var tile = theme == AppTheme.Light ? ((SolidColorBrush)palette["WidgetTileFill"]).Color : C("#14FFFFFF"); // Design/Widgets.xaml
            looks.Add(("glass " + theme, theme, ((LinearGradientBrush)palette["WidgetPopupFill"]).GradientStops.Select(s => s.Color).ToArray(), tile));
        }
        foreach (var style in ThemeStyles.All.Where(s => s.Id != ThemeStyles.Glass))
            looks.Add((style.Id, style.Base, [C(style.Popup)], C(style.Tile)));

        var low = new List<string>();
        foreach (var (name, theme, card, tile) in looks)
        {
            // High contrast makes the card opaque; otherwise a little of the black or white behind it shows through.
            var least = (from stop in card
                         from behind in new[] { Colors.Black, Colors.White }
                         from solid in new[] { false, true }
                         let under = GlassQuality.Over(Color.FromArgb(solid ? (byte)0xFF : stop.A, stop.R, stop.G, stop.B), behind)
                         select GlassQuality.Contrast(ClockWidget.HolidayColor(theme), GlassQuality.Over(tile, under))).Min();
            if (least < 3) low.Add(FormattableString.Invariant($"{name} {least:0.00}"));
        }
        Assert.Empty(low);
    });
}
