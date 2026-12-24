using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Controls;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class RegionUnitsTests
{
    [Theory]
    [InlineData(0, false, "0°")]
    [InlineData(0, true, "32°")]
    [InlineData(100, true, "212°")]
    [InlineData(-40, true, "-40°")]
    [InlineData(21.4, false, "21°")]
    [InlineData(21.4, true, "71°")]
    [InlineData(-0.4, false, "0°")]
    [InlineData(double.NaN, true, "–")]
    [InlineData(double.PositiveInfinity, false, "–")]
    public void TheReportStaysInCelsiusAndIsConvertedWhenShown(double celsius, bool fahrenheit, string shown) =>
        Assert.Equal(shown, RegionUnits.Degrees(celsius, fahrenheit));

    /// <summary>LOCALE_IMEASURE: 0 is metric, 1 is US.</summary>
    [Theory]
    [InlineData("auto", true, false)]
    [InlineData("auto", false, true)]
    [InlineData(null, false, true)]
    [InlineData("kelvin", true, false)]
    [InlineData("c", false, false)]
    [InlineData("f", true, true)]
    public void AutoFollowsTheRegionAndAChoiceDoesNot(string? setting, bool metric, bool fahrenheit) =>
        Assert.Equal(fahrenheit, RegionUnits.IsFahrenheit(setting, metric));

    [Fact]
    public void WindowsSaysWhetherTheRegionIsMetric() =>
        // The user's own region on the machine that runs the test: .NET reads the same Windows setting.
        Assert.Equal(RegionInfo.CurrentRegion.IsMetric, RegionUnits.Metric);

    [Fact]
    public void TheUnitIsSavedComparedAndAnOldFileMeansAuto()
    {
        Assert.Equal("auto", new WidgetSettings().TemperatureUnit);
        Assert.Equal("auto", WidgetSettings.Default.TemperatureUnit);
        Assert.NotEqual(new WidgetSettings(), new WidgetSettings(TemperatureUnit: "f"));

        var folder = Directory.CreateTempSubdirectory("dockhaven-units-");
        try
        {
            var path = Path.Combine(folder.FullName, "feature-settings.json");
            File.WriteAllText(path, """{ "Widgets": { "WeatherCity": "Oslo" } }""");
            var store = new DockSettingsStore(path);
            var (old, error) = store.Load();
            Assert.Null(error);
            Assert.Equal("auto", old.WidgetOptions.TemperatureUnit);
            Assert.Null(store.Save(old with { Widgets = old.WidgetOptions with { TemperatureUnit = "f" } }));
            Assert.Equal("f", store.Load().Settings.WidgetOptions.TemperatureUnit);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void TheDesktopWidgetsWriteTheChosenUnit()
    {
        var settings = Desk.Settings;
        try
        {
            Desk.Settings = () => new WidgetSettings(TemperatureUnit: "f");
            Assert.Equal("68°", WeatherHub.Temp(20));
            Desk.Settings = () => new WidgetSettings(TemperatureUnit: "c");
            Assert.Equal("20°", WeatherHub.Temp(20));
        }
        finally { Desk.Settings = settings; }
    }

    [Fact]
    public void StandbyWritesTheChosenUnit() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var face = new StandbyFace(() => { }, () => { }, () => { });
        var report = new WeatherReport("Oslo", 20, 0, true, 10, 25, [], [], DateTime.Now);
        face.ShowWeather(report, fahrenheit: true);
        Assert.Equal(["68°", "77° / 50°"], Texts());
        face.ShowWeather(report, fahrenheit: false);
        Assert.Equal(["20°", "25° / 10°"], Texts());

        string[] Texts()
        {
            var card = typeof(StandbyFace).GetField("_weather", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(face)!;
            string Text(string name) => ((TextBlock)card.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(card)!).Text;
            return [Text("Head"), Text("Foot")];
        }
    });

    [Fact]
    public void TheSettingsPickerShowsTheSavedUnitAndHandsOverTheChoice() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        Assert.NotNull(FeaturePages.ById("Units")!.Builder);
        var chosen = new List<string>();
        var box = SettingsWindow.TemperaturePicker("f", chosen.Add);
        Assert.Equal(2, box.SelectedIndex);
        Assert.NotEmpty(System.Windows.Automation.AutomationProperties.GetName(box));
        box.SelectedIndex = 1;
        box.SelectedIndex = 0;
        Assert.Equal(["c", "auto"], chosen);
        Assert.Equal(0, SettingsWindow.TemperaturePicker("kelvin", chosen.Add).SelectedIndex);
    });

    [Fact]
    public void ANewUnitShowsAtOnce() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var tile = new WeatherWidget();
        var feed = typeof(WeatherWidget).GetField("_weather", hidden)!.GetValue(tile)!;
        var settings = new WidgetSettings(TemperatureUnit: "c");
        tile.ApplySettings(settings);
        typeof(WeatherRefresh).GetProperty("Report", hidden)!.SetValue(feed, new WeatherReport("Oslo", 20, 0, true, 10, 25, [], [], DateTime.Now));
        tile.ApplySettings(settings with { TemperatureUnit = "f" });
        Assert.Equal("68°", ((TextBlock)typeof(WeatherWidget).GetField("_temperature", hidden)!.GetValue(tile)!).Text);

        // The desktop widgets that show the weather beside a clock or an agenda hear of it from the hub.
        var desk = Desk.Settings;
        var told = 0;
        void Count() => told++;
        try
        {
            Desk.Settings = () => settings;
            WeatherHub.Instance.SettingsMayHaveChanged();
            WeatherHub.Instance.Updated += Count;
            WeatherHub.Instance.SettingsMayHaveChanged();
            Assert.Equal(0, told);
            Desk.Settings = () => settings with { TemperatureUnit = "f" };
            WeatherHub.Instance.SettingsMayHaveChanged();
            Assert.Equal(1, told);
        }
        finally
        {
            WeatherHub.Instance.Updated -= Count;
            Desk.Settings = desk;
        }
    });
}
