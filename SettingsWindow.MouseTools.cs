using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings, Tools: a switch for each mouse tool and an action for each spare button.</summary>
public partial class SettingsWindow
{
    private void BuildMouseToolsPanel(StackPanel panel) =>
        OnFeatureRefresh(MouseToolsControls(panel, () => _preferences.Current.MouseTools ?? new(),
            change => SaveFeature(s => s with { MouseTools = change(s.MouseTools ?? new()).Clean() }), () => PowerToys.MouseTools()));

    /// <summary>Fills <paramref name="panel"/>; what comes back sets the controls again from what is saved.</summary>
    internal static Action MouseToolsControls(Panel panel, Func<MouseToolsSettings> current,
        Action<Func<MouseToolsSettings, MouseToolsSettings>> change, Func<(bool Find, bool Hide)> powerToys)
    {
        var refreshes = new List<Action>();

        TextBlock Note(string key)
        {
            var note = new TextBlock { Text = UiText.Get(key), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 2, 10) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            note.SetResourceReference(TextBlock.FontSizeProperty, "TextSizeCaption");
            panel.Children.Add(note);
            return note;
        }

        void Row(string key, Control control)
        {
            AutomationProperties.SetName(control, UiText.Get(key));
            DockPanel.SetDock(control, Dock.Right);
            var label = new TextBlock { Text = UiText.Get(key) };
            label.SetResourceReference(FrameworkElement.StyleProperty, "SettingsRowLabel");
            var row = new Border { Child = new DockPanel { Children = { control, label } } };
            row.SetResourceReference(FrameworkElement.StyleProperty, "SettingsRow");
            panel.Children.Add(row);
        }

        // Checked and Unchecked, not Click: a screen reader flips a switch without one.
        CheckBox Switch(string key, Func<MouseToolsSettings, bool> get, Func<MouseToolsSettings, bool, MouseToolsSettings> set)
        {
            var box = new CheckBox { IsChecked = get(current()) };
            box.SetResourceReference(FrameworkElement.StyleProperty, "SettingsSwitch");
            Row(key, box);
            box.Checked += (_, _) => change(s => set(s, true));
            box.Unchecked += (_, _) => change(s => set(s, false));
            refreshes.Add(() => box.IsChecked = get(current()));
            return box;
        }

        var actions = ShortcutActions.All.ToList();
        void Button(string key, Func<MouseToolsSettings, string?> get, Func<MouseToolsSettings, string?, MouseToolsSettings> set)
        {
            int Index() => actions.FindIndex(action => action.Id == get(current())) + 1; // 0: nothing of ours
            var list = new ComboBox
            {
                MinWidth = 240, VerticalAlignment = VerticalAlignment.Center,
                ItemsSource = actions.Select(action => action.Title()).Prepend(UiText.Get("MouseToolsNoAction")).ToList(),
                SelectedIndex = Index()
            };
            Row(key, list);
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedIndex >= 0) change(s => set(s, list.SelectedIndex == 0 ? null : actions[list.SelectedIndex - 1].Id));
            };
            refreshes.Add(() => list.SelectedIndex = Index());
        }

        var shake = Switch("MouseToolsShake", s => s.Shake, (s, on) => s with { Shake = on });
        var ctrl = Switch("MouseToolsCtrl", s => s.CtrlTwice, (s, on) => s with { CtrlTwice = on });
        Note("MouseToolsFindHelp");
        var findTaken = Note("MouseToolsPowerToysFind");
        var hide = Switch("MouseToolsHide", s => s.HideWhileTyping, (s, on) => s with { HideWhileTyping = on });
        Note("MouseToolsHideHelp");
        var hideTaken = Note("MouseToolsPowerToysHide");
        Switch("MouseToolsRings", s => s.ClickRings, (s, on) => s with { ClickRings = on });
        Button("MouseToolsMiddle", s => s.Middle, (s, id) => s with { Middle = id });
        Button("MouseToolsBack", s => s.Back, (s, id) => s with { Back = id });
        Button("MouseToolsForward", s => s.Forward, (s, id) => s with { Forward = id });
        Note("MouseToolsHelp");

        void Rest()
        {
            var (find, hiding) = powerToys();
            shake.IsEnabled = ctrl.IsEnabled = !find;
            hide.IsEnabled = !hiding;
            findTaken.Visibility = find ? Visibility.Visible : Visibility.Collapsed;
            hideTaken.Visibility = hiding ? Visibility.Visible : Visibility.Collapsed;
        }
        refreshes.Add(Rest);
        Rest();
        return () => refreshes.ForEach(refresh => refresh());
    }
}
