using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings, Glass style: Classic or Lens, and four sliders for the lens.</summary>
public partial class SettingsWindow
{
    private LensSettings LensNow => (_preferences.Current.GlassLens ?? new LensSettings()).Clean();
    private void SaveLens(LensSettings value) => _preferences.Save(_preferences.Current with { GlassLens = value.Clean() });

    private void ShowLens()
    {
        _fillingHotCorners = true;
        LensPanel.Children.Clear();
        var now = LensNow;
        var (row, style) = Combo(UiText.Get("LensStyle"), [UiText.Get("LensClassic"), UiText.Get("LensLens")], now.Enabled ? 1 : 0);
        style.SelectionChanged += (_, _) => { if (!_fillingHotCorners && style.SelectedIndex >= 0) { SaveLens(LensNow with { Enabled = style.SelectedIndex == 1 }); ShowLens(); } };
        LensPanel.Children.Add(row);
        if (now.Enabled)
        {
            LensPanel.Children.Add(LensSlider("LensRefraction", now.Refraction, v => LensNow with { Refraction = v }));
            LensPanel.Children.Add(LensSlider("LensAberration", now.Aberration, v => LensNow with { Aberration = v }));
            LensPanel.Children.Add(LensSlider("LensHighlight", now.Highlight, v => LensNow with { Highlight = v }));
            LensPanel.Children.Add(LensSlider("LensBlur", now.Blur, v => LensNow with { Blur = v }));
        }
        _fillingHotCorners = false;
    }

    private StackPanel LensSlider(string key, int value, Func<int, LensSettings> change)
    {
        var label = UiText.Get(key);
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = value, Width = 240, TickFrequency = 10, IsSnapToTickEnabled = false, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) => { if (!_fillingHotCorners) SaveLens(change((int)Math.Round(e.NewValue))); };
        var row = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(new TextBlock { Text = label });
        row.Children.Add(slider);
        return row;
    }
}
