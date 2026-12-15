using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>One brightness slider for every display that accepts it (laptop panel, DDC/CI monitors). Hidden until added from the widget list.</summary>
public sealed class BrightnessWidget : DockWidget
{
    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private int _generation;

    public BrightnessWidget()
    {
        _tile = Ui.Tile(Ui.Icon("IconSun", 18), (_, _) => Toggle(), 12);
        _tile.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("[Widget_brightness]") { Source = UiText.Current });
        _tile.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding("[Widget_brightness]") { Source = UiText.Current });
        _popup = new WidgetPopup(_tile);
        _popup.Closed += (_, _) => _generation++;
    }

    public override string Id => WidgetIds.Brightness;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();
    public override void Stop() => _popup.Close();

    private void Toggle()
    {
        if (!_popup.IsOpen) Build();
        _popup.Toggle();
    }

    private void Build()
    {
        var generation = ++_generation;
        var root = new StackPanel();
        root.Children.Add(Ui.Header(UiText.Get("Widget_brightness"), () => _popup.Close(),
            Ui.IconButton(Ui.Icon("IconRefresh", 13), (_, _) => Build(), UiText.Get("Refresh"))));
        var rows = new StackPanel();
        var reading = Ui.Text(UiText.Get("BrightnessReading"), 12, brushKey: "TextSecondary");
        rows.Children.Add(reading);
        root.Children.Add(rows);
        _popup.SetContent(root, 320);
        _ = Fill(rows, generation);
    }

    /// <summary>Reads the displays off the UI thread (it can take a second on a slow monitor) and fills the card when they are known.</summary>
    private async Task Fill(StackPanel rows, int generation)
    {
        var displays = Displays.Read();
        List<MonitorBrightness.Control> controls;
        try { controls = await Task.Run(() => MonitorBrightness.Read(displays)); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or System.Management.ManagementException or UnauthorizedAccessException)
        {
            AppLog.Write($"Brightness read: {ex.Message}");
            controls = [];
        }
        if (generation != _generation) return; // closed or rebuilt while reading
        rows.Children.Clear();
        foreach (var control in controls) rows.Children.Add(Row(control));
        if (controls.Count == 0)
        {
            var none = Ui.Text(UiText.Get("BrightnessNone"), 12, brushKey: "TextSecondary");
            none.TextWrapping = TextWrapping.Wrap;
            rows.Children.Add(none);
        }
    }

    private FrameworkElement Row(MonitorBrightness.Control control)
    {
        var title = Ui.Text(control.Name, 12, FontWeights.SemiBold);
        var percent = Ui.Text(UiText.Percent(control.Percent), 10.5, brushKey: "TextSecondary");
        percent.Width = 34;
        percent.TextAlignment = TextAlignment.Right;
        percent.VerticalAlignment = VerticalAlignment.Center;
        var problem = Ui.Text("", 10.5, brushKey: "DangerText");
        problem.TextWrapping = TextWrapping.Wrap;
        problem.Visibility = Visibility.Collapsed;
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = control.Percent, SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center };
        slider.SetResourceReference(FrameworkElement.StyleProperty, "WidgetSlider");
        System.Windows.Automation.AutomationProperties.SetName(slider, UiText.Format("BrightnessOf", control.Name));
        var dispatcher = slider.Dispatcher;
        var sender = new LatestValueSender(value => Task.Run(() => MonitorBrightness.Set(control, value)), ok => dispatcher.BeginInvoke(() =>
        {
            problem.Text = ok ? "" : UiText.Format("BrightnessFailed", control.Name);
            problem.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        }));
        slider.ValueChanged += (_, e) =>
        {
            percent.Text = UiText.Percent((int)Math.Round(e.NewValue));
            sender.Post((int)Math.Round(e.NewValue));
        };
        var line = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(percent, Dock.Right);
        line.Children.Add(percent);
        line.Children.Add(slider);
        var row = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
        row.Children.Add(title);
        row.Children.Add(line);
        row.Children.Add(problem);
        return row;
    }
}
