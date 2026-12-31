using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

/// <summary>What the Automations place reads and changes, so a test can stand in for the window.</summary>
internal sealed record AutomationPage(
    Func<IReadOnlyList<AutomationRule>> Rules,
    Action<Func<IReadOnlyList<AutomationRule>, IReadOnlyList<AutomationRule>>> Save,
    Func<string, IReadOnlyList<(string Value, string Label)>> Choices,
    Func<string, bool> Confirm,
    AutomationLog Log,
    Func<string> Note);

/// <summary>Settings, Automations: the rules in words with a switch each, a form for a new one, and the recent runs.</summary>
public partial class SettingsWindow
{
    private Action? _automationLogShown;

    private void BuildAutomationsPanel(StackPanel panel)
    {
        var app = (App)Application.Current;
        var log = app.AutomationRunner?.Log ?? new AutomationLog();
        var refresh = AutomationControls(panel, new AutomationPage(
            () => _preferences.Current.Automations?.Rules ?? [],
            change => SaveFeature(s => s with { Automations = new AutomationsSettings { Rules = change(s.Automations?.Rules ?? []) }.Clean() }),
            AutomationChoices,
            question => MessageBox.Show(this, question, Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes,
            log, AutomationNote));
        OnFeatureRefresh(refresh);

        // The place is built again after a language change: the old one stops listening, and so does a closed window.
        void Stop()
        {
            if (_automationLogShown is { } shown) log.Changed -= shown;
        }
        if (_automationLogShown is null) Closed += (_, _) => Stop();
        Stop();
        _automationLogShown = refresh;
        log.Changed += refresh;
    }

    private IReadOnlyList<(string Value, string Label)> AutomationChoices(string kind)
    {
        var settings = _preferences.Current;
        return kind switch
        {
            "app" => OpenApps(((App)Application.Current).Tracker.Snapshot).Where(a => Workspaces.Acceptable(a.Key)).ToList(),
            "display" => Displays.Read().Select(d => (d.Key, d.Id)).ToList(),
            "profile" => (DockProfileLogic.Clean(settings.DockProfiles).Profiles ?? []).Select(p => (p.Name, p.Name)).ToList(),
            "workspace" => (settings.Workspaces ?? []).Select(w => (w.Id, w.Name)).ToList(),
            _ => (settings.Shortcuts ?? []).Where(s => Automations.Openable(s.Target)).Select(s => (s.Target, s.Name)).ToList()
        };
    }

    /// <summary>Why a rule of this list cannot work on this PC right now.</summary>
    private string AutomationNote()
    {
        var settings = _preferences.Current;
        var rules = settings.Automations?.Rules ?? [];
        bool When(string trigger) => rules.Any(r => r.Trigger == trigger);
        var notes = new List<string>();
        if (When("wifi") && RadioControls.IsOnWifi() && string.IsNullOrEmpty(RadioControls.CurrentNetworkName())) notes.Add(UiText.Get("AutomationsWifiLocation"));
        if (When("prayer") && string.IsNullOrEmpty(settings.WidgetOptions.PrayerCity)) notes.Add(UiText.Get("AutomationsNoCity"));
        if (When("battery") && BatteryStatus.Read() is null) notes.Add(UiText.Get("AutomationsNoBattery"));
        if (settings.ThemeBySun && rules.Any(r => r.Action == "theme")) notes.Add(UiText.Get("AutomationsThemeBySun"));
        return string.Join("\n", notes);
    }

    /// <summary>Values that are the same on every PC, or null where the person types (a time, a network name) or the PC offers them.</summary>
    private static IReadOnlyList<(string Value, string Label)>? FixedChoices(string kind) => kind switch
    {
        "battery" => new[] { 10, 20, 30, 50 }.Select(n => ($"below:{n}", UiText.Format("AutomationsBatteryBelow", n)))
            .Concat(new[] { 80, 90, 100 }.Select(n => ($"above:{n}", UiText.Format("AutomationsBatteryAbove", n)))).ToList(),
        "usb" => new[] { "any", "storage", "phone", "audio" }.Select(v => (v, UiText.Get("AutomationsUsb_" + v))).ToList(),
        "focus" => new[] { "start", "end" }.Select(v => (v, UiText.Get("AutomationsFocus_" + v))).ToList(),
        "prayer" => PrayerReminder.Prayers.Select(v => (v, UiText.Get("Pray" + v))).ToList(),
        "theme" => [("dark", UiText.Get("Dark")), ("light", UiText.Get("Light"))],
        "volume" => Enumerable.Range(0, 11).Select(i => ((i * 10).ToString(CultureInfo.InvariantCulture), FormattableString.Invariant($"{i * 10}%"))).ToList(),
        "awake" => KeepAwake.Choices.Select(m => (m.ToString(CultureInfo.InvariantCulture), KeepAwake.ChoiceText(m)))
            .Append(("off", UiText.Get("KeepAwakeStop"))).ToList(),
        _ => null
    };

    internal static Action AutomationControls(StackPanel panel, AutomationPage page)
    {
        static TextBlock Line(string text, double top = 6) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
        static Button Press(string key)
        {
            var button = new Button { Content = UiText.Get(key), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            button.SetResourceReference(FrameworkElement.StyleProperty, "SettingsButton");
            AutomationProperties.SetName(button, UiText.Get(key));
            return button;
        }
        string Label(string kind, string value) =>
            (FixedChoices(kind) ?? (kind is "time" or "wifi" ? [] : page.Choices(kind))).FirstOrDefault(c => c.Value == value).Label
            ?? (kind is "app" or "open" ? Workspaces.AppName(value) : value);
        string Describe(AutomationRule rule) => UiText.Format("AutomationsRuleText", rule.Name,
            UiText.Format("AutomationsWhen_" + rule.Trigger, Label(rule.Trigger, rule.Value)),
            UiText.Format("AutomationsThen_" + rule.Action, Label(rule.Action, rule.Argument)));

        // For a program or an address the question shows the whole of it, not only the name on the dock.
        bool Ask(AutomationRule rule, string words) =>
            page.Confirm(UiText.Format("AutomationsConfirm", words) + (rule.Action == "open" ? "\n\n" + rule.Argument : ""));

        panel.Children.Add(Line(UiText.Get("AutomationsAbout"), 0));
        var note = Line("");
        var list = new StackPanel();
        panel.Children.Add(note);
        panel.Children.Add(list);

        var rows = new Dictionary<string, (StackPanel Row, CheckBox On, TextBlock Imported)>();
        var shown = "";
        Button? add = null;
        var log = new StackPanel();
        var empty = Line(UiText.Get("AutomationsNoRuns"));
        var clear = Press("AutomationsClear");

        void Change(Func<IReadOnlyList<AutomationRule>, IReadOnlyList<AutomationRule>> change)
        {
            page.Save(change);
            Refresh();
        }

        // The rows stay while only a switch changes, so the keyboard keeps its place.
        void Refresh()
        {
            var rules = page.Rules();
            var text = page.Note();
            note.Text = text;
            note.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var described = rules.Select(r => (Rule: r, Words: Describe(r))).ToList();
            var now = string.Join("\n", described.Select(d => d.Rule.Id + d.Words));
            if (now != shown)
            {
                shown = now;
                list.Children.Clear();
                rows.Clear();
                foreach (var (rule, words) in described)
                {
                    var id = rule.Id;
                    var on = new CheckBox { Content = new TextBlock { Text = words, TextWrapping = TextWrapping.Wrap }, VerticalContentAlignment = VerticalAlignment.Center };
                    AutomationProperties.SetName(on, words);
                    on.Click += (_, _) =>
                    {
                        var wanted = on.IsChecked == true;
                        // A rule someone else wrote is read in words before it may act.
                        if (wanted && page.Rules().FirstOrDefault(r => r.Id == id) is { Imported: true } imported && !Ask(imported, words))
                        {
                            on.IsChecked = false;
                            return;
                        }
                        Change(all => all.Select(r => r.Id == id ? r with { On = wanted, Imported = r.Imported && !wanted } : r).ToArray());
                    };
                    var delete = Press("AutomationsDelete");
                    AutomationProperties.SetName(delete, UiText.Get("AutomationsDelete"));
                    delete.Margin = new Thickness(8, 0, 0, 0);
                    delete.Click += (_, _) => Change(all => all.Where(r => r.Id != id).ToArray());
                    DockPanel.SetDock(delete, Dock.Right);
                    var row = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Children = { new DockPanel { Children = { delete, on } } } };
                    list.Children.Add(row);
                    rows[id] = (row, on, Line(UiText.Get("AutomationsImported"), 2));
                }
            }
            foreach (var rule in rules)
            {
                if (!rows.TryGetValue(rule.Id, out var row)) continue;
                row.On.IsChecked = rule.On;
                if (!rule.Imported) row.Row.Children.Remove(row.Imported);
                else if (!row.Row.Children.Contains(row.Imported)) row.Row.Children.Add(row.Imported);
            }
            if (add is not null) add.IsEnabled = rules.Count < Automations.MaxRules;

            log.Children.Clear();
            foreach (var run in page.Log.Recent)
                // The marks keep a date in one piece on a right-to-left page.
                log.Children.Add(Line("\u200E" + run.At.ToString("d", CultureInfo.CurrentCulture) + " " + TimeFormat.Short(run.At.TimeOfDay) + "\u200E · " + run.Rule + " · "
                    + UiText.Get("AutomationsResult_" + run.Result), 3));
            empty.Visibility = page.Log.Recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            clear.Visibility = page.Log.Recent.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---- A new rule ----
        panel.Children.Add(new TextBlock { Text = UiText.Get("AutomationsNew"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 0) });
        var name = new TextBox { Width = 220, MaxLength = 40, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(name, UiText.Get("AutomationsName"));
        var trigger = new ComboBox { ItemsSource = Automations.Triggers.Select(t => UiText.Get("AutomationsTrigger_" + t)).ToList(), MinWidth = 180, Margin = new Thickness(0, 0, 8, 0) };
        var action = new ComboBox { ItemsSource = Automations.Actions.Select(a => UiText.Get("AutomationsAction_" + a)).ToList(), MinWidth = 180, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(trigger, UiText.Get("AutomationsWhen"));
        AutomationProperties.SetName(action, UiText.Get("AutomationsThen"));
        var value = new ContentControl { IsTabStop = false };
        var argument = new ContentControl { IsTabStop = false };
        var problem = Line("", 4);

        // A list where the values are known, a text box where the person types.
        void Offer(ContentControl holder, string kind, string key)
        {
            Control control;
            if (kind is "time" or "wifi") control = new TextBox { Width = 180, MaxLength = kind == "time" ? 5 : 64 };
            else
            {
                var choices = FixedChoices(kind) ?? page.Choices(kind);
                control = new ComboBox
                {
                    ItemsSource = choices.Select(c => new ComboBoxItem { Content = c.Label, Tag = c.Value }).ToList(),
                    SelectedIndex = choices.Count > 0 ? 0 : -1, MinWidth = 180
                };
            }
            AutomationProperties.SetName(control, UiText.Get(key));
            holder.Content = control;
        }
        static string Chosen(ContentControl holder) => holder.Content switch
        {
            TextBox box => box.Text.Trim(),
            ComboBox { SelectedItem: ComboBoxItem { Tag: string tag } } => tag,
            _ => ""
        };
        trigger.SelectionChanged += (_, _) =>
        {
            var kind = Automations.Triggers[trigger.SelectedIndex];
            Offer(value, kind, "AutomationsValue");
            problem.Text = kind switch { "time" => UiText.Get("AutomationsHintTime"), "wifi" => UiText.Get("AutomationsHintWifi"), _ => "" };
        };
        action.SelectionChanged += (_, _) => Offer(argument, Automations.Actions[action.SelectedIndex], "AutomationsArgument");
        trigger.SelectedIndex = 0;
        action.SelectedIndex = 0;

        add = Press("AutomationsAdd");
        add.Margin = new Thickness(0, 8, 0, 0);
        add.Click += (_, _) =>
        {
            var when = Automations.Triggers[trigger.SelectedIndex];
            var then = Automations.Actions[action.SelectedIndex];
            var (watched, does) = (Chosen(value), Chosen(argument));
            if (when == "time" && TimeOnly.TryParseExact(watched, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                watched = time.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (!Automations.ValidValue(when, watched) || !Automations.ValidArgument(then, does))
            {
                problem.Text = UiText.Get("AutomationsInvalid");
                return;
            }
            var typed = ThemeFile.CleanName(name.Text) ?? UiText.Format("AutomationsRuleDefault", page.Rules().Count + 1);
            var rule = new AutomationRule(Automations.NewId(), typed, when, watched, then, does, On: true);
            if (then is "open" or "workspace" && !Ask(rule, Describe(rule))) return;
            problem.Text = "";
            name.Text = "";
            Change(all => [.. all, rule]);
        };

        panel.Children.Add(Line(UiText.Get("AutomationsName")));
        panel.Children.Add(name);
        panel.Children.Add(Line(UiText.Get("AutomationsWhen")));
        panel.Children.Add(new WrapPanel { Children = { trigger, value } });
        panel.Children.Add(Line(UiText.Get("AutomationsThen")));
        panel.Children.Add(new WrapPanel { Children = { action, argument } });
        panel.Children.Add(problem);
        panel.Children.Add(add);

        // ---- Recent runs ----
        clear.Margin = new Thickness(0, 6, 0, 0);
        clear.Click += (_, _) => { page.Log.Clear(); Refresh(); };
        panel.Children.Add(new TextBlock { Text = UiText.Get("AutomationsRecent"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 0) });
        panel.Children.Add(empty);
        panel.Children.Add(log);
        panel.Children.Add(clear);
        Refresh();
        return Refresh;
    }
}
