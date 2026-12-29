using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: every per-app rule in one list, with its opacity, always on top and starting place.</summary>
public partial class SettingsWindow
{
    private Action? _windowRulesShown;

    private void BuildWindowRulesPanel(StackPanel panel)
    {
        var app = (App)Application.Current;
        var refresh = WindowRulesControls(panel, () => app.Prefs.WindowRules,
            (key, rule) =>
            {
                app.Change(() => AppRules.Set(app.Prefs.WindowRules, key, rule));
                app.Placement.NotifyRulesChanged();
            },
            () => OpenApps(app.Tracker.Snapshot),
            key => PlaceNow(app.Tracker.Snapshot, key, app.LastForeground),
            WindowOpacity.Shared.Refusal);

        // The place is built again after a language change: the old one stops listening, and so does a closed window.
        void Stop()
        {
            if (_windowRulesShown is not { } shown) return;
            app.Placement.RulesChanged -= shown;
            WindowOpacity.Shared.RefusalsChanged -= shown;
        }
        void Closing(object? sender, EventArgs e) => Stop();
        if (_windowRulesShown is null) Closed += Closing;
        Stop();
        _windowRulesShown = refresh;
        app.Placement.RulesChanged += refresh;
        WindowOpacity.Shared.RefusalsChanged += refresh;
    }

    /// <summary>The apps that have a window open, by the name their rule is saved under.</summary>
    internal static List<(string Key, string Name)> OpenApps(IReadOnlyList<Models.TrackedWindow> windows) => windows
        .Select(window => (Key: window.DockTarget ?? "", window.Title))
        .Where(window => window.Key.Length > 0)
        .DistinctBy(window => window.Key, StringComparer.OrdinalIgnoreCase)
        .Select(window => (window.Key, AppName(window.Key, window.Title)))
        .OrderBy(window => window.Item2, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    private static string AppName(string key, string? title = null) =>
        InstalledApp.IsShellTarget(key) ? title ?? key[InstalledApp.ShellPrefix.Length..] : Path.GetFileNameWithoutExtension(key);

    /// <summary>The name an app is listed and read out under: with where it is when another app of the list has the same one.</summary>
    private static string Listed(string key, string name, IEnumerable<(string Key, string Name)> all) =>
        all.Any(other => !other.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && other.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))
            ? $"{name} ({(InstalledApp.IsShellTarget(key) ? key[InstalledApp.ShellPrefix.Length..] : Path.GetDirectoryName(key))})"
            : name;

    /// <summary>Where a window of the app is now, as parts of its display's work area; the one in front goes first.</summary>
    private static (AppWindowPosition, string Display)? PlaceNow(IReadOnlyList<Models.TrackedWindow> windows, string key, nint front)
    {
        var rules = new Dictionary<string, AppWindowRule>(StringComparer.OrdinalIgnoreCase) { [key] = new() };
        var displays = Displays.Read();
        foreach (var window in windows.Where(window => AppRules.FindKey(rules, window) is not null)
            .OrderByDescending(window => window.Handle == front))
        {
            if (NativeWindows.Minimized(window.Handle) || WindowPlacement.IsZoomed(window.Handle)) continue;
            var monitor = Displays.MonitorFromWindow(window.Handle, 2);
            var display = displays.FirstOrDefault(d => d.Handle == monitor);
            var frame = Displays.VisibleBounds(window.Handle);
            if (display.Handle != 0 && !frame.IsEmpty) return (AppWindowPosition.From(frame, display.Work), display.Key);
        }
        return null;
    }

    /// <summary>The list itself. Returns what brings it up to date; the lines and their controls stay, so the keyboard keeps its place.</summary>
    internal static Action WindowRulesControls(StackPanel panel, Func<IReadOnlyDictionary<string, AppWindowRule>> rules,
        Action<string, AppWindowRule> save, Func<IReadOnlyList<(string Key, string Name)>> open,
        Func<string, (AppWindowPosition, string Display)?> here, Func<string, LookRefusal?> refusal)
    {
        var refreshing = false;
        var lines = new Dictionary<string, (string Name, Action Show)>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<(string Key, string Name)> All() => lines.Select(line => (line.Key, line.Value.Name)).Concat(open());
        void ShowAll()
        {
            foreach (var line in lines.Values.ToArray()) line.Show();
        }
        var list = new StackPanel();
        var none = Note("WindowRules_None");

        var add = new ComboBox { MinWidth = 220 };
        AutomationProperties.SetName(add, UiText.Get("WindowRules_Add"));
        var addLabel = new TextBlock { Text = UiText.Get("WindowRules_Add") };
        addLabel.SetResourceReference(StyleProperty, "SettingsRowLabel");
        void Offer()
        {
            add.Items.Clear();
            var all = All().ToList();
            foreach (var app in open().Where(app => !lines.ContainsKey(app.Key)))
                add.Items.Add(new ComboBoxItem { Content = Listed(app.Key, app.Name, all), Tag = app, ToolTip = app.Key });
        }
        add.DropDownOpened += (_, _) => Offer();
        // A button, not the choice itself: the arrow keys change the choice of a closed list.
        var addNow = new Button { Content = UiText.Get("WindowRules_AddButton"), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        add.SelectionChanged += (_, _) => addNow.IsEnabled = add.SelectedItem is not null;
        addNow.Click += (_, _) =>
        {
            if (add.SelectedItem is not ComboBoxItem { Tag: ValueTuple<string, string> (var key, var name) }) return;
            Line(key, name);
            ShowAll(); // a line of the same name gets its longer one
            Offer();
        };

        void Line(string key, string name)
        {
            if (lines.ContainsKey(key)) return;
            AppWindowRule Rule() => rules().TryGetValue(key, out var saved) ? saved : new();
            var named = new List<(DependencyObject Control, string TextKey)>();
            T Named<T>(T control, string textKey) where T : DependencyObject
            {
                named.Add((control, textKey));
                return control;
            }
            var line = new StackPanel();
            var card = new Border { Child = line };
            card.SetResourceReference(StyleProperty, "SettingsRow");

            var title = new TextBlock { ToolTip = key, TextWrapping = TextWrapping.Wrap };
            title.SetResourceReference(StyleProperty, "SettingsRowLabel");
            AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level3);
            var remove = Button("WindowRules_Remove");
            DockPanel.SetDock(remove, Dock.Right);
            line.Children.Add(new DockPanel { Children = { remove, title } });
            var other = Note();
            line.Children.Add(other);

            var opacity = new ComboBox { MinWidth = 90, Margin = new Thickness(8, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            Named(opacity, "WindowRules_Opacity");
            var onTop = Named(new CheckBox { Content = UiText.Get("AlwaysOnTop"), VerticalAlignment = VerticalAlignment.Center }, "AlwaysOnTop");
            var label = new TextBlock { Text = UiText.Get("WindowRules_Opacity"), VerticalAlignment = VerticalAlignment.Center };
            var floats = Named(new CheckBox { Content = UiText.Get("Tiling_RuleFloat"), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 0, 0, 0) }, "Tiling_RuleFloat");
            line.Children.Add(new WrapPanel { Margin = new Thickness(0, 8, 0, 0), Children = { label, opacity, onTop, floats } });

            var place = Note();
            var savePlace = Button("WindowRules_SavePlace");
            var forget = Button("WindowRules_ForgetPlace");
            line.Children.Add(place);
            line.Children.Add(new WrapPanel { Children = { savePlace, forget } });
            var missing = Note("WindowRules_NoWindow");
            missing.Visibility = Visibility.Collapsed;
            var refused = Note();
            line.Children.Add(missing);
            line.Children.Add(refused);

            void Show()
            {
                var was = refreshing;
                refreshing = true;
                var rule = Rule();
                var shown = Listed(key, name, All());
                title.Text = shown;
                foreach (var (control, textKey) in named) AutomationProperties.SetName(control, UiText.Get(textKey) + ", " + shown);
                var value = rule.Opacity == 0 ? 100 : rule.Opacity;
                if (!opacity.Items.Cast<ComboBoxItem>().Any(item => (int)item.Tag == value))
                {
                    opacity.Items.Clear();
                    foreach (var percent in new[] { 100, 90, 80, 70, 60, 50, 40, WindowOpacity.Least, value }.Distinct().OrderDescending())
                        opacity.Items.Add(new ComboBoxItem { Content = UiText.Percent(percent), Tag = percent });
                }
                opacity.SelectedItem = opacity.Items.Cast<ComboBoxItem>().First(item => (int)item.Tag == value);
                onTop.IsChecked = rule.OnTop;
                floats.IsChecked = rule.Float;
                var says = new[]
                {
                    rule.Display.Length > 0 && rule.Position is null ? UiText.Get("WindowRules_Display") : null,
                    rule.Maximize ? UiText.Get("WindowRules_Maximized") : null,
                    rule.HideFromDock ? UiText.Get("AppRuleHideFromDock") : null,
                    rule.AutoHideInFront ? UiText.Get("AppRuleDockAwayInFront") : null
                };
                other.Text = string.Join(" · ", says.Where(text => text is not null));
                other.Visibility = other.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                place.Text = rule.Position is { } position
                    ? UiText.Format("WindowRules_PlaceSaved", UiText.Percent(position.Width * 100), UiText.Percent(position.Height * 100))
                    : UiText.Get("WindowRules_NoPlace");
                forget.Visibility = rule.Position is null ? Visibility.Collapsed : Visibility.Visible;
                var why = refusal(key);
                refused.Text = why is null ? "" : UiText.Get(why switch
                {
                    LookRefusal.OwnDrawing => "WindowRules_RefusedDrawing",
                    LookRefusal.Layered => "WindowRules_RefusedLayered",
                    LookRefusal.Administrator => "WindowRules_RefusedAdmin",
                    LookRefusal.Place => "WindowRules_RefusedPlace",
                    _ => "WindowRules_Refused"
                });
                refused.Visibility = why is null ? Visibility.Collapsed : Visibility.Visible;
                refreshing = was;
            }
            void Save(AppWindowRule rule)
            {
                if (refreshing) return;
                save(key, rule);
                Show();
            }
            Button Button(string textKey)
            {
                return Named(new Button { Content = UiText.Get(textKey), Margin = new Thickness(0, 6, 8, 0) }, textKey);
            }
            opacity.SelectionChanged += (_, _) =>
            {
                if ((opacity.SelectedItem as ComboBoxItem)?.Tag is int percent) Save(Rule() with { Opacity = percent });
            };
            // Not Click: Narrator's toggle does not raise it.
            onTop.Checked += (_, _) => Save(Rule() with { OnTop = true });
            onTop.Unchecked += (_, _) => Save(Rule() with { OnTop = false });
            floats.Checked += (_, _) => Save(Rule() with { Float = true });
            floats.Unchecked += (_, _) => Save(Rule() with { Float = false });
            savePlace.Click += (_, _) =>
            {
                var now = here(key);
                missing.Visibility = now is null ? Visibility.Visible : Visibility.Collapsed;
                if (now is var (position, display)) Save(Rule() with { Position = position, Display = display, Maximize = false });
            };
            forget.Click += (_, _) =>
            {
                Save(Rule() with { Position = null, Display = "" });
                savePlace.Focus(); // this button goes
            };
            remove.Click += (_, _) =>
            {
                lines.Remove(key);
                list.Children.Remove(card);
                none.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                save(key, new());
                add.Focus();
            };

            lines[key] = (name, Show);
            list.Children.Add(card);
            none.Visibility = Visibility.Collapsed;
            Show();
        }

        void Refresh()
        {
            refreshing = true;
            var names = open();
            foreach (var key in rules().Keys.Order(StringComparer.OrdinalIgnoreCase))
                Line(key, AppName(key, names.FirstOrDefault(app => app.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Name));
            ShowAll();
            Offer();
            refreshing = false;
        }

        var help = Note("WindowRules_Help");
        help.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(help);
        // A grid, so that Tab takes the list before the button after it.
        var choose = new Grid { Children = { addLabel, add, addNow } };
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            choose.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        Grid.SetColumn(add, 1);
        Grid.SetColumn(addNow, 2);
        var addRow = new Border { Child = choose };
        addRow.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(addRow);
        panel.Children.Add(none);
        panel.Children.Add(list);
        Refresh();
        return Refresh;

        static TextBlock Note(string? key = null)
        {
            var note = new TextBlock { Text = key is null ? "" : UiText.Get(key), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
            note.SetResourceReference(ForegroundProperty, "TextSecondary");
            return note;
        }
    }
}
