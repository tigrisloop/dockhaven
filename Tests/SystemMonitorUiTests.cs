using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.Tests;

[Collection("UiText")]
public sealed class SystemMonitorUiTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static SystemMetrics Metrics(FakeSource source) => new(() => source, run => run(), () => false, Timeout.InfiniteTimeSpan);

    private static List<string> Texts(DependencyObject root) => ScreenReader.Walk(root).OfType<TextBlock>().Select(text => text.Text).ToList();

    [Fact]
    public void TheIslandGraphSamplesOnlyWhileItCanBeSeen() => Sta.Run(() =>
    {
        var app = TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var before = app.FeaturePreferences.Current;
        var source = new FakeSource { Next = new() { Cpu = 34, Ram = 61, Gpu = 12, Disk = 3, Down = 2048, Up = 10, Temperature = 54 } };
        var metrics = Metrics(source);
        var island = new IslandWindow { Metrics = metrics };
        try
        {
            var graph = (FrameworkElement)typeof(IslandWindow).GetField("_monitor", Hidden)!.GetValue(island)!;
            var detail = (TextBlock)typeof(IslandWindow).GetField("_monitorDetail", Hidden)!.GetValue(island)!;
            var open = typeof(IslandWindow).GetMethod("SetOpen", Hidden)!;

            Assert.Null(app.FeaturePreferences.Save(before with { SystemMonitor = null }));
            island.ShowSystemMonitor();
            Assert.False(metrics.Running);
            Assert.Equal(Visibility.Collapsed, graph.Visibility);

            Assert.Null(app.FeaturePreferences.Save(before with { SystemMonitor = new() { IslandGraph = true }, Widgets = before.WidgetOptions with { TemperatureUnit = "c" } }));
            island.ShowSystemMonitor();
            Assert.True(metrics.Running);
            metrics.Tick();
            Assert.Equal(Visibility.Visible, graph.Visibility);
            Assert.Contains(UiText.Percent(34), string.Join(" ", Texts(graph)));
            Assert.Equal(MetricParts.Basic, source.Asked); // closed, only the cheap calls

            ((FrameworkElement)island.Content).FlowDirection = FlowDirection.RightToLeft; // as in Arabic
            open.Invoke(island, [true]);
            metrics.Tick();
            Assert.Equal(MetricParts.All, source.Asked);
            foreach (var part in new[] { UiText.Percent(61), UiText.Percent(12), string.Format(UiText.Get("SystemMonitorDisk"), UiText.Percent(3)), "54°" }) Assert.Contains(part, detail.Text);
            Assert.Equal(FlowDirection.LeftToRight, detail.FlowDirection); // or Arabic puts "MB/s" before its number

            island.SetSuppressed(true);
            Assert.False(metrics.Running);
            Assert.Equal(Visibility.Collapsed, graph.Visibility);

            Assert.Null(app.FeaturePreferences.Save(before with { SystemMonitor = new() }));
            island.ShowSystemMonitor();
            Assert.False(metrics.Running);
        }
        finally
        {
            island.Close();
            Assert.False(metrics.Running);
            LiveActivities.Shared.Turn(false);
            app.FeaturePreferences.Save(before);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void TheDockWidgetWatchesOnlyWhileItIsLive() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var source = new FakeSource();
        var metrics = Metrics(source);
        // The widget follows the language for as long as the program runs: the test takes that back, or a later
        // language change would reach a widget of this thread.
        var language = typeof(UiText).GetField("PropertyChanged", Hidden)!;
        var listeners = language.GetValue(UiText.Current);
        var widget = new SystemWidget { Metrics = metrics };
        Assert.False(metrics.Running);
        widget.Start();
        Assert.True(metrics.Running);
        widget.SetLive(false);
        Assert.False(metrics.Running);
        widget.SetLive(true);
        metrics.Tick();
        Assert.Equal(MetricParts.Card, source.Asked); // the tile shows video memory
        widget.Stop();
        Assert.False(metrics.Running);
        widget.SetLive(true); // a stopped widget stays stopped
        Assert.False(metrics.Running);
        language.SetValue(UiText.Current, listeners);
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    [Fact]
    public void TheWidgetHidesTheRowsItHasNoValueFor() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        Assert.Empty(SystemWidget.MoreReadings(new SystemReading(), fahrenheit: false));
        var some = string.Join("|", SystemWidget.MoreReadings(new() { Disk = 7 }, fahrenheit: false).SelectMany(Texts));
        Assert.Contains(UiText.Percent(7), some);
        Assert.DoesNotContain("°", some);
        var all = string.Join("|", SystemWidget.MoreReadings(new() { Gpu = 40, Disk = 7, Down = 1024, Up = 0, Temperature = 50 }, fahrenheit: true).SelectMany(Texts));
        Assert.Contains(UiText.Percent(40), all);
        Assert.Contains("122°", all);
        var arabic = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
        foreach (var card in SystemWidget.MoreReadings(new() { Down = 1024, Up = 0 }, fahrenheit: false)) arabic.Children.Add(card);
        var speeds = ScreenReader.Walk(arabic).OfType<TextBlock>().Single(text => text.Text.Contains(SystemHub.Speed(1024), StringComparison.Ordinal));
        Assert.Equal(FlowDirection.LeftToRight, speeds.FlowDirection);
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    [Fact]
    public void TheDesktopWidgetsShareTheSampler() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var source = new FakeSource { Next = new() { Cpu = 25, Ram = 50, RamUsed = 4, RamTotal = 8, Down = 100, Up = 200 } };
        var metrics = Metrics(source);
        var hub = SystemHub.Instance;
        var before = hub.Metrics;
        hub.Metrics = metrics;
        void Updated() { }
        try
        {
            hub.Subscribe(Updated);
            Assert.True(metrics.Running);
            metrics.Tick();
            Assert.Equal((25d, 50d, 100d, 200d), (hub.Cpu, hub.RamPercent, hub.Down, hub.Up));
            Assert.Equal((4UL, 8UL), (hub.RamUsed, hub.RamTotal));
            Assert.Equal(MetricParts.Network, source.Asked);
            source.Next = new(); // counters that give nothing keep the last value
            metrics.Tick();
            Assert.Equal((25d, 100d), (hub.Cpu, hub.Down));
            hub.Unsubscribe(Updated);
            Assert.False(metrics.Running);
        }
        finally
        {
            hub.Metrics = before;
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });

    [Fact]
    public void TheDockMessageCardHasRoomForTwoAlerts() => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var hud = (DockHud)Activator.CreateInstance(typeof(DockHud), nonPublic: true)!;
        var label = (TextBlock)typeof(DockHud).GetField("_label", Hidden)!.GetValue(hud)!;
        var body = (FrameworkElement)typeof(DockHud).GetField("_body", Hidden)!.GetValue(hud)!;
        label.Text = "Processor at 97% · busiest: Google Chrome\nMemory 92% full · largest: Visual Studio Code";
        body.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        body.Arrange(new Rect(body.DesiredSize));
        body.UpdateLayout();
        Assert.Equal(TextWrapping.Wrap, label.TextWrapping);
        Assert.True(((FrameworkElement)label.Parent).ActualHeight >= label.DesiredSize.Height - 0.5);
        Assert.True(label.DesiredSize.Height > 34);
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    });

    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 3)]
    public void SettingsSaveTheGraphAndTheAlertLevels(bool hasTemperature, int boxes) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        UiText.Current.SetLanguage(AppLanguage.English);
        var folder = Directory.CreateTempSubdirectory("dockhaven-monitor-ui-");
        var probe = SettingsWindow.HasTemperature;
        SettingsWindow.HasTemperature = () => hasTemperature;
        try
        {
            var preferences = new ApplicationPreferences(new DockSettingsStore(Path.Combine(folder.FullName, "settings.json")));
            // A level from a file that is not in the list must stay shown, not read as "off".
            preferences.Save(preferences.Current with { SystemMonitor = new() { MemoryAlert = 85 } });
            var window = (SettingsWindow)RuntimeHelpers.GetUninitializedObject(typeof(SettingsWindow));
            typeof(SettingsWindow).GetField("_preferences", Hidden)!.SetValue(window, preferences);
            typeof(SettingsWindow).GetField("_featureRefreshes", Hidden)!.SetValue(window, new List<Action>());
            var panel = new StackPanel();
            typeof(SettingsWindow).GetMethod("BuildSystemMonitorPanel", Hidden)!.Invoke(window, [panel]);

            List<ComboBox> Shown() => ScreenReader.Walk(panel).OfType<ComboBox>().Where(box => ((FrameworkElement)box.Parent).Visibility == Visibility.Visible).ToList();
            var until = Environment.TickCount64 + 5000;
            do
            {
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
                Dispatcher.PushFrame(frame);
                Thread.Sleep(20);
            } while (Shown().Count != boxes && Environment.TickCount64 < until);
            Thread.Sleep(100);
            Assert.Equal(boxes, Shown().Count);

            var graph = Assert.Single(ScreenReader.Walk(panel).OfType<CheckBox>());
            Assert.False(graph.IsChecked);
            graph.IsChecked = true;
            Assert.True(preferences.Current.SystemMonitor!.IslandGraph);

            var memory = Shown()[1];
            Assert.Equal(UiText.Percent(85), memory.SelectedItem);
            memory.SelectedIndex = 0;
            Assert.Equal(0, preferences.Current.SystemMonitor.MemoryAlert);
            var cpu = Shown()[0];
            cpu.SelectedIndex = cpu.Items.IndexOf(UiText.Percent(90));
            Assert.Equal(90, preferences.Current.SystemMonitor.CpuAlert);
        }
        finally
        {
            SettingsWindow.HasTemperature = probe;
            folder.Delete(true);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    });
}
