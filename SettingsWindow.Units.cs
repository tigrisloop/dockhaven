using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the temperature unit. It lives in the widget settings, beside the weather city.</summary>
public partial class SettingsWindow
{
    private void BuildUnitsPanel(StackPanel panel)
    {
        var box = TemperaturePicker(_preferences.Current.WidgetOptions.TemperatureUnit,
            unit => SaveFeature(s => s with { Widgets = s.WidgetOptions with { TemperatureUnit = unit } }));
        OnFeatureRefresh(() => box.SelectedIndex = IndexOfUnit(_preferences.Current.WidgetOptions.TemperatureUnit));
        panel.Children.Add(box);
        var help = new TextBlock { Text = UiText.Get("UnitsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        help.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        help.SetResourceReference(TextBlock.FontSizeProperty, "TextSizeCaption");
        panel.Children.Add(help);
    }

    private static readonly string[] TemperatureUnits = ["auto", "c", "f"];

    private static int IndexOfUnit(string? unit) => Math.Max(0, Array.IndexOf(TemperatureUnits, unit));

    internal static ComboBox TemperaturePicker(string? saved, Action<string> choose)
    {
        var box = new ComboBox
        {
            MinWidth = 260, HorizontalAlignment = HorizontalAlignment.Left,
            ItemsSource = new[] { UiText.Get("UnitsAuto"), UiText.Get("UnitsCelsius"), UiText.Get("UnitsFahrenheit") },
            SelectedIndex = IndexOfUnit(saved)
        };
        AutomationProperties.SetName(box, UiText.Get("SetPage_Units"));
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) choose(TemperatureUnits[box.SelectedIndex]); };
        return box;
    }
}
