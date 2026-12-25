using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings, Keyboard: every shortcut with its keys, and the labels of the four older shortcut switches.</summary>
public partial class SettingsWindow
{
    private void BuildHotkeysPanel(StackPanel panel)
    {
        var help = new TextBlock { Text = UiText.Get("HotkeysHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -4, 0, 12) };
        help.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        panel.Children.Add(help);
        var app = (App)Application.Current;
        var rows = ShortcutActions.All.Select(action =>
            new ShortcutRecorderBox(action.Id, () => _preferences.Current, change => SaveFeature(change), () => app.Shortcuts)).ToList();
        foreach (var row in rows)
        {
            var border = new Border { Child = row };
            border.SetResourceReference(StyleProperty, "SettingsRow");
            panel.Children.Add(border);
        }
        OnFeatureRefresh(() => rows.ForEach(row => row.Refresh()));
    }

    /// <summary>The four switches that were here before name their keys as they are now, also after a change or a new language.</summary>
    private void TrackShortcutLabels()
    {
        void Show()
        {
            foreach (var (box, id) in new[] { (ScreenTextHotkeyToggle, "screentext"), (ColorPickerHotkeyToggle, "colorpicker"), (QuietHotkeyToggle, "quiet"), (StandbyHotkeyToggle, "standby") })
            {
                var action = ShortcutActions.ById(id)!;
                var keys = ShortcutActions.ChordOf(_preferences.Current, action)?.Display ?? UiText.Get("HotkeysNone");
                var text = UiText.Format("HotkeysSwitch", action.Title(), keys);
                AutomationProperties.SetName(box, text);
                if (FindLogicalChildren<TextBlock>((DependencyObject)box.Parent).FirstOrDefault() is { } label) label.Text = text;
            }
        }
        System.ComponentModel.PropertyChangedEventHandler language = (_, _) => Show();
        EventHandler changed = (_, _) => Show();
        UiText.Current.PropertyChanged += language;
        _preferences.Changed += changed;
        Closed += (_, _) =>
        {
            UiText.Current.PropertyChanged -= language;
            _preferences.Changed -= changed;
        };
        Show();
    }
}
