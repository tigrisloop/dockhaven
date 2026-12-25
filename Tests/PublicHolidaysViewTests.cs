using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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

    private static void CacheToday()
    {
        var folder = Directory.CreateDirectory(Path.Combine(DataFolder.Root, "holidays"));
        var today = DateOnly.FromDateTime(DateTime.Today);
        File.WriteAllText(Path.Combine(folder.FullName, $"ZZ-{today.Year}.json"),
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
        var box = SettingsWindow.HolidayPicker(null, chosen.Add);
        Assert.Equal("", box.SelectedValue);
        Assert.NotEmpty(AutomationProperties.GetName(box));
        box.SelectedValue = "IQ";
        box.SelectedValue = "";
        Assert.Equal(["IQ", ""], chosen);
        Assert.Equal("TR", SettingsWindow.HolidayPicker("tr", chosen.Add).SelectedValue);
    });
}
