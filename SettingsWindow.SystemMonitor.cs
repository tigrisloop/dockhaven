using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the system monitor's island graph and its alert levels, all off at first.</summary>
public partial class SettingsWindow
{
    private static readonly int[] AlertPercents = [0, 80, 90, 95];
    private static readonly int[] AlertDegrees = [0, 75, 80, 85, 90];

    /// <summary>Is there a temperature to watch? Loads the driver's library, so it is asked off the window thread.</summary>
    internal static Func<bool> HasTemperature = () => NvidiaMemory.Read() is not null && NvidiaMemory.Temperature() is not null;

    private void BuildSystemMonitorPanel(StackPanel panel)
    {
        SystemMonitorSettings Saved() => _preferences.Current.SystemMonitor ?? new();
        void Save(SystemMonitorSettings changed)
        {
            // Only a real change is written: filling the controls raises their events too.
            if (changed != Saved()) SaveFeature(s => s with { SystemMonitor = changed.Clean() });
        }
        void Help(string key)
        {
            var help = new TextBlock { Text = UiText.Get(key), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
            help.SetResourceReference(ForegroundProperty, "TextSecondary");
            panel.Children.Add(help);
        }

        var graph = new CheckBox();
        graph.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(graph, UiText.Get("SystemMonitorGraphSetting"));
        AutomationProperties.SetHelpText(graph, UiText.Get("SystemMonitorGraphHelp"));
        DockPanel.SetDock(graph, Dock.Right);
        // Not Click: Narrator's toggle does not raise it.
        graph.Checked += (_, _) => Save(Saved() with { IslandGraph = true });
        graph.Unchecked += (_, _) => Save(Saved() with { IslandGraph = false });
        var label = new TextBlock { Text = UiText.Get("SystemMonitorGraphSetting") };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { graph, label } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);
        Help("SystemMonitorGraphHelp");
        Help("SystemMonitorAlertsHelp");

        var shows = new List<Action> { () => graph.IsChecked = Saved().IslandGraph };
        FrameworkElement Alert(string key, int[] levels, Func<int, string> write,
            Func<SystemMonitorSettings, int> read, Func<SystemMonitorSettings, int, SystemMonitorSettings> change)
        {
            var (line, box) = Combo(UiText.Get(key), [], -1);
            int[] offered = [];
            void Fill()
            {
                // A level from a file that is not offered is added, so the box never reads "off" for an alert that is on.
                offered = [.. levels.Append(read(Saved())).Distinct().Order()];
                box.ItemsSource = offered.Select(level => level == 0 ? UiText.Get("SystemMonitorOff") : write(level)).ToList();
                box.SelectedIndex = Array.IndexOf(offered, read(Saved()));
            }
            Fill();
            box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) Save(change(Saved(), offered[box.SelectedIndex])); };
            shows.Add(Fill);
            panel.Children.Add(line);
            return line;
        }

        Alert("SystemMonitorCpuSetting", AlertPercents, v => UiText.Percent(v), s => s.CpuAlert, (s, v) => s with { CpuAlert = v });
        Alert("SystemMonitorMemorySetting", AlertPercents, v => UiText.Percent(v), s => s.MemoryAlert, (s, v) => s with { MemoryAlert = v });
        Alert("SystemMonitorGpuSetting", AlertPercents, v => UiText.Percent(v), s => s.GpuAlert, (s, v) => s with { GpuAlert = v });
        var temperature = Alert("SystemMonitorTemperatureSetting", AlertDegrees,
            v => RegionUnits.Degrees(v, RegionUnits.IsFahrenheit(_preferences.Current.WidgetOptions.TemperatureUnit)),
            s => s.TemperatureAlert, (s, v) => s with { TemperatureAlert = v });

        // Only where there is a temperature to read; an alert that is already set stays visible.
        if (Saved().TemperatureAlert == 0)
        {
            temperature.Visibility = Visibility.Collapsed;
            var probe = HasTemperature;
            _ = Task.Run(() => { if (probe()) temperature.Dispatcher.BeginInvoke(() => temperature.Visibility = Visibility.Visible); });
        }

        void Show() { foreach (var show in shows) show(); }
        graph.IsChecked = Saved().IslandGraph;
        OnFeatureRefresh(Show);
    }
}
