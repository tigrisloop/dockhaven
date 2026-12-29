using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Tiling;

namespace Dockhaven;

/// <summary>Settings: tiling per display, off at first, with its layout and gap.</summary>
public partial class SettingsWindow
{
    private Action? _tilingShown;

    private void BuildTilingPanel(StackPanel panel)
    {
        var show = TilingControls(panel, () => _preferences.Current.Tiling ?? new(),
            (key, change) => SaveFeature(s => s with { Tiling = (s.Tiling ?? new()).With(key, change).Clean() }),
            Displays.Read, FancyZones.Running, SelectFeature);
        // Nothing tells when FancyZones starts: it is looked for again when this window comes to the front.
        if (_tilingShown is null) Activated += (_, _) => _tilingShown?.Invoke();
        _tilingShown = show;
        OnFeatureRefresh(show);
    }

    /// <summary>The place itself. Returns what brings it up to date.</summary>
    internal static Action TilingControls(StackPanel panel, Func<TilingSettings> now, Action<string, Func<TilingDisplay, TilingDisplay>> save,
        Func<Display[]> displays, Func<bool> fancyZones, Action<string> open)
    {
        var refreshing = false;
        TextBlock Note(string key)
        {
            var note = new TextBlock { Text = UiText.Get(key), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
            note.SetResourceReference(ForegroundProperty, "TextSecondary");
            panel.Children.Add(note);
            return note;
        }
        void Link(string textKey, string page)
        {
            var button = new Button { Content = UiText.Get(textKey), HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 6, 0, 0) };
            button.Click += (_, _) => open(page);
            panel.Children.Add(button);
        }

        Note("Tiling_Help");
        var warning = Note("Tiling_FancyZones");
        AutomationProperties.SetLiveSetting(warning, AutomationLiveSetting.Polite);
        var shows = new List<Action<TilingSettings>>();
        foreach (var (display, index) in displays().Select((display, index) => (display, index)))
        {
            var key = display.Key;
            var name = UiText.Format("Tiling_Display", index + 1);
            var on = new CheckBox();
            on.SetResourceReference(StyleProperty, "SettingsSwitch");
            AutomationProperties.SetName(on, name);
            DockPanel.SetDock(on, Dock.Right);
            var title = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap };
            title.SetResourceReference(StyleProperty, "SettingsRowLabel");

            ComboBox Combo(string labelKey, WrapPanel row)
            {
                var combo = new ComboBox { MinWidth = 120, Margin = new Thickness(8, 0, 16, 0) };
                AutomationProperties.SetName(combo, UiText.Get(labelKey) + ", " + name);
                row.Children.Add(new TextBlock { Text = UiText.Get(labelKey), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(combo);
                return combo;
            }
            var choices = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var layout = Combo("Tiling_Layout", choices);
            foreach (var kind in Enum.GetNames<TilingLayout>())
                layout.Items.Add(new ComboBoxItem { Content = UiText.Get("Tiling_Layout" + kind), Tag = kind });
            var gap = Combo("Tiling_Gap", choices);

            var row = new Border { Child = new StackPanel { Children = { new DockPanel { Children = { on, title } }, choices } } };
            row.SetResourceReference(StyleProperty, "SettingsRow");
            panel.Children.Add(row);

            void Save(Func<TilingDisplay, TilingDisplay> change)
            {
                if (!refreshing) save(key, change);
            }
            // Not Click: Narrator's toggle does not raise it.
            on.Checked += (_, _) => Save(d => d with { Enabled = true });
            on.Unchecked += (_, _) => Save(d => d with { Enabled = false });
            layout.SelectionChanged += (_, _) =>
            {
                if ((layout.SelectedItem as ComboBoxItem)?.Tag is string kind) Save(d => d with { Layout = kind });
            };
            gap.SelectionChanged += (_, _) =>
            {
                if ((gap.SelectedItem as ComboBoxItem)?.Tag is int size) Save(d => d with { Gap = size });
            };
            shows.Add(settings =>
            {
                var saved = settings.Clean().Displays?.GetValueOrDefault(key) ?? new();
                on.IsChecked = saved.Enabled;
                layout.SelectedItem = layout.Items.Cast<ComboBoxItem>().First(item => (string)item.Tag == saved.Layout);
                if (!gap.Items.Cast<ComboBoxItem>().Any(item => (int)item.Tag == saved.Gap))
                {
                    gap.Items.Clear();
                    foreach (var size in new[] { 0, 4, 8, 12, 16, 24, 32, saved.Gap }.Distinct().Order())
                        gap.Items.Add(new ComboBoxItem { Content = size, Tag = size });
                }
                gap.SelectedItem = gap.Items.Cast<ComboBoxItem>().First(item => (int)item.Tag == saved.Gap);
            });
        }
        Note("Tiling_Keys");
        Link("WindowCommands_SetKeys", "Hotkeys");
        Note("Tiling_Rules");
        Link("Tiling_OpenRules", "WindowRules");

        void Show()
        {
            refreshing = true;
            warning.Visibility = fancyZones() ? Visibility.Visible : Visibility.Collapsed;
            var settings = now();
            foreach (var row in shows) row(settings);
            refreshing = false;
        }
        Show();
        return Show;
    }
}
