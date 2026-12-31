using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dockhaven.DesktopWidgets;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// The system monitor in the island (Settings, "Graph in the island"): the last minute of processor load beside the clock, and the
/// other readings in the open panel. It watches the shared sampler only while the pill is on screen.
/// </summary>
public sealed partial class IslandWindow
{
    private const int MonitorPoints = 30; // a minute

    private readonly Sparkline _monitorLine = new()
    {
        Width = 40, Height = 16, Maximum = 100, LineThickness = 1.5, VerticalAlignment = VerticalAlignment.Center,
        Stroke = new SolidColorBrush(Color.FromRgb(0x39, 0x87, 0xE5)), FlowDirection = FlowDirection.LeftToRight // time runs to the right
    };
    private readonly TextBlock _monitorValue = Label(12.5, FontWeights.Normal);
    private readonly StackPanel _monitor = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _monitorDetail = new()
    {
        FontSize = 12, Opacity = 0.8, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed,
        FlowDirection = FlowDirection.LeftToRight // numbers with units and arrows: right to left would break them apart
    };
    private readonly List<double> _monitorHistory = [];
    private MetricsWatch? _monitorWatch;

    internal SystemMetrics Metrics { get; init; } = SystemMetrics.Shared;

    /// <summary>Starts or ends watching to match what holds now. Asked where <see cref="Visualize"/> is, and when the panel opens or closes.</summary>
    internal void ShowSystemMonitor()
    {
        if (_app.FeaturePreferences.Current.SystemMonitor?.IslandGraph != true || _closed || _suppressed || StandbyWindow.IsOpen)
        {
            _monitorWatch?.Dispose();
            _monitorWatch = null;
            _monitorHistory.Clear();
            _monitor.Visibility = _monitorDetail.Visibility = Visibility.Collapsed;
            return;
        }
        if (_monitorWatch is null)
        {
            if (_monitor.Children.Count == 0)
            {
                _monitorValue.Margin = new Thickness(5, 0, 0, 0);
                _monitor.Children.Add(_monitorLine);
                _monitor.Children.Add(_monitorValue);
            }
            _monitorValue.Text = "CPU –";
            _monitorLine.SetValues([]);
            _monitorWatch = Metrics.Watch(TakeMonitor);
            _monitor.Visibility = Visibility.Visible;
        }
        _monitorWatch.Parts = _open ? MetricParts.All : MetricParts.Basic;
        _monitorDetail.Visibility = _open && _monitorDetail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TakeMonitor(SystemReading reading)
    {
        if (_monitorWatch is null) return;
        if (reading.Cpu is { } cpu)
        {
            _monitorHistory.Add(cpu);
            if (_monitorHistory.Count > MonitorPoints) _monitorHistory.RemoveAt(0);
            _monitorValue.Text = "CPU " + UiText.Percent(cpu);
            _monitorLine.SetValues([.. _monitorHistory]);
        }
        if (!_open) return;

        var fahrenheit = RegionUnits.IsFahrenheit(_app.FeaturePreferences.Current.WidgetOptions.TemperatureUnit);
        string Line(params string?[] parts) => string.Join("  ·  ", parts.Where(part => part is not null));
        var load = Line(
            reading.Ram is { } ram ? "RAM " + UiText.Percent(ram) : null,
            reading.Gpu is { } gpu ? "GPU " + UiText.Percent(gpu) : null,
            // The marks keep an Arabic word, its number and its percent sign together on this left-to-right line.
            reading.Disk is { } disk ? "\u200F" + UiText.Format("SystemMonitorDisk", UiText.Percent(disk)) + "\u200F" : null);
        var rest = Line(
            reading.Down is { } down ? "↓ " + SystemHub.Speed(down) : null,
            reading.Up is { } up ? "↑ " + SystemHub.Speed(up) : null,
            reading.Temperature is { } degrees ? RegionUnits.Degrees(degrees, fahrenheit) : null);
        _monitorDetail.Text = string.Join("\n", new[] { load, rest }.Where(line => line.Length > 0));
        _monitorDetail.Visibility = _monitorDetail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
