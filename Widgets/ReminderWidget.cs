using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Water / coffee or tea / break / eye-rest reminder: every chosen number of minutes it chimes and shows a message at the top of
/// the screen. The tile shows what it reminds of and when; the card picks the kind and the interval (or off), and
/// for water counts today's glasses and for coffee or tea today's cups against a daily goal (the same counter file; coffee stays quiet after the chosen time). One timer waits for the next reminder; nothing polls in between.
/// </summary>
public sealed class ReminderWidget : DockWidget
{
    private static readonly int[] Intervals = [20, 30, 45, 60, 90];
    private static readonly string[] Kinds = ["water", "coffee", "break", "eyes"];
    private static readonly int[] Goals = [1, 2, 3, 4, 5, 6, 8];
    private static readonly string[] QuietTimes = ["14:00", "16:00", "18:00", "20:00", "22:00"];

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly ContentControl _icon = new() { Focusable = false, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _title;
    private readonly TextBlock _next;
    private readonly DispatcherTimer _due = new(DispatcherPriority.Normal);
    private readonly DispatcherTimer _label = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
    private DateTime _nextAt;
    private (string Kind, int Minutes) _applied;

    public ReminderWidget()
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _title = Ui.Text("", 12, FontWeights.SemiBold);
        _next = Ui.Text("", 10, brushKey: "TextSecondary");
        text.Children.Add(_title);
        text.Children.Add(_next);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_icon);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Clicked());
        _tile.MouseRightButtonUp += (_, e) =>
        {
            if (Kind != "coffee") return;
            Count(-1);
            e.Handled = true;
        };
        _popup = new WidgetPopup(_tile);
        _due.Tick += (_, _) => Remind();
        _label.Tick += (_, _) => Render();
        UiText.Current.PropertyChanged += (_, _) => { if (_started) Render(); }; // a hidden widget does no work when the language changes
        Render();
    }

    public override string Id => WidgetIds.Reminder;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    // Hidden widgets get their settings too; only a shown one reminds.
    private bool _started;

    public override void Start()
    {
        _started = true;
        _applied = default;
        ApplySettings(Current);
    }

    public override void Stop()
    {
        _started = false;
        _due.Stop();
        _label.Stop();
        _popup.Close();
        _applied = default;
    }

    public override void SetLive(bool live)
    {
        if (live && _due.IsEnabled) _label.Start();
        else _label.Stop();
        Render();
    }

    public override void ApplySettings(WidgetSettings settings)
    {
        var wanted = (settings.ReminderKind, settings.ReminderMinutes);
        if (_started && wanted != _applied)
        {
            _applied = wanted;
            Schedule();
        }
        Render();
    }

    private string Kind => Array.IndexOf(Kinds, Current.ReminderKind) >= 0 ? Current.ReminderKind : "water";

    /// <summary>The text key suffix: "coffee" or "tea" for the cup reminder, else the kind.</summary>
    private string Name(string kind) => kind == "coffee" ? DrinkCounts.Drink(Current.CupDrink) : kind;

    // Water and the cup reminder each count in their own slot of the shared daily file.
    private int Count(string kind) => DrinkCounts.Get(kind, DateTime.Today);

    private void Count(int delta)
    {
        DrinkCounts.Add(Kind == "coffee" ? "coffee" : "water", delta, DateTime.Today);
        // Drinking now restarts the wait, so the next reminder comes a full interval later.
        if (delta > 0 && Current.ReminderMinutes > 0) Schedule();
        Render();
    }

    private int Goal => Math.Clamp(Current.CupGoal, 1, 20);

    private void Clicked()
    {
        if (Kind == "coffee" && !System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control)) Count(1);
        else Toggle();
    }

    private void Schedule()
    {
        _due.Stop();
        if (Current.ReminderMinutes <= 0)
        {
            _label.Stop();
            return;
        }
        _nextAt = DateTime.Now.AddMinutes(Current.ReminderMinutes);
        _due.Interval = TimeSpan.FromMinutes(Current.ReminderMinutes);
        _due.Start();
        _label.Start();
    }

    private void Remind()
    {
        _nextAt = DateTime.Now + _due.Interval;
        // After the chosen time the cup reminder stays silent (the timer keeps its rhythm, so the morning needs no restart).
        if (Kind != "coffee" || !DrinkCounts.IsQuiet(DateTime.Now, Current.CupsQuietAfter))
        {
            SystemSounds.Asterisk.Play();
            Ui.ShowHud(IconKey(Kind), UiText.Get("ReminderNow_" + Name(Kind)));
        }
        Render();
    }

    private static string IconKey(string kind) => kind switch { "break" or "coffee" => "IconCoffee", "eyes" => "IconEye", _ => "IconDroplet" };

    private void Render()
    {
        var kind = Kind;
        var on = Current.ReminderMinutes > 0 && _due.IsEnabled;
        _icon.Content = Ui.Icon(IconKey(kind), 15, on ? Ui.Solid(kind == "water" ? "#FF64D2FF" : kind is "break" or "coffee" ? "#FFFF9F0A" : "#FF30D158") : null);
        _title.Text = UiText.Get("ReminderKind_" + Name(kind));
        var minutes = Math.Max(0, (int)Math.Ceiling((_nextAt - DateTime.Now).TotalMinutes));
        var glasses = Count("water");
        var cups = Count("coffee");
        _next.Text = kind == "coffee" ? $"{cups}/{Goal}" + (on ? " · " + UiText.Format("ReminderNext", minutes) : "")
            : !on ? UiText.Get("ReminderOff")
            : kind == "water" && glasses > 0 ? UiText.Format("ReminderNextGlasses", minutes, glasses)
            : UiText.Format("ReminderNext", minutes);
        _tile.ToolTip = kind == "coffee" ? UiText.Get("CupsTileHint")
            : on ? UiText.Plural("ReminderEvery", Current.ReminderMinutes) : UiText.Get("ReminderOffHint");
        System.Windows.Automation.AutomationProperties.SetName(_tile, kind == "coffee"
            ? $"{_title.Text}, {UiText.Plural("CupsNarrate", Goal, cups)}"
            : $"{_title.Text}, {_next.Text}");
    }

    private void Toggle()
    {
        if (_popup.IsOpen)
        {
            _popup.Close();
            return;
        }
        Build();
        _popup.Toggle();
    }

    private void Build()
    {
        var root = new StackPanel();
        root.Children.Add(Ui.Header(UiText.Get("ReminderTitle"), () => _popup.Close()));
        var kinds = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-2, 0, -2, 0) };
        foreach (var kind in Kinds)
        {
            var button = Ui.Pill(UiText.Get("ReminderShort_" + Name(kind)), (_, _) =>
            {
                UpdateSettings(s => s with { ReminderKind = kind, ReminderMinutes = s.ReminderMinutes > 0 ? s.ReminderMinutes : 30 });
                Build();
            }, IconKey(kind));
            button.ToolTip = UiText.Get("ReminderKind_" + Name(kind));
            button.Margin = new Thickness(2);
            if (Kind == kind) button.SetResourceReference(Control.BackgroundProperty, "WidgetAccent");
            kinds.Children.Add(button);
        }
        root.Children.Add(kinds);
        var hint = Ui.Text(UiText.Get("ReminderInterval"), 11, brushKey: "TextSecondary");
        hint.Margin = new Thickness(0, 12, 0, 6);
        root.Children.Add(hint);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(-2, 0, -2, 0) };
        foreach (var minutes in Intervals.Prepend(0))
        {
            var button = Ui.Pill(minutes == 0 ? UiText.Get("ReminderOffShort") : UiText.Format("FocusMinutes", minutes), (_, _) =>
            {
                UpdateSettings(s => s with { ReminderMinutes = minutes });
                _popup.Close();
            });
            button.Margin = new Thickness(2);
            if (Current.ReminderMinutes == minutes) button.SetResourceReference(Control.BackgroundProperty, "WidgetAccent");
            grid.Children.Add(button);
        }
        root.Children.Add(grid);
        if (Kind is "water" or "coffee")
        {
            var cups = Kind == "coffee";
            var now = Count(cups ? "coffee" : "water");
            var count = Ui.Text(cups ? UiText.Plural("CupsToday", now) : UiText.Format("ReminderGlasses", now), 12, FontWeights.SemiBold);
            var drink = Ui.Pill(UiText.Get(cups ? "CupsHad" : "ReminderDrank"), (_, _) =>
            {
                Count(1);
                Build();
            }, "IconPlus");
            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(drink, Dock.Right);
            row.Children.Add(drink);
            row.Children.Add(count);
            root.Children.Add(row);
            if (now > 0)
            {
                var undo = Ui.Pill(UiText.Get("CupsUndo"), (_, _) =>
                {
                    Count(-1);
                    Build();
                });
                undo.Margin = new Thickness(0, 6, 0, 0);
                undo.HorizontalAlignment = HorizontalAlignment.Left;
                root.Children.Add(undo);
            }
        }
        if (Kind == "coffee") AddCupOptions(root);
        _popup.SetContent(root, 330);
    }

    private void AddCupOptions(StackPanel root)
    {
        void Section(string key)
        {
            var title = Ui.Text(UiText.Get(key), 11, brushKey: "TextSecondary");
            title.Margin = new Thickness(0, 12, 0, 6);
            root.Children.Add(title);
        }

        void Choices<T>(IEnumerable<T> values, Func<T, string> label, Func<T, bool> selected, Action<T> choose, int columns)
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns, Margin = new Thickness(-2, 0, -2, 0) };
            foreach (var value in values)
            {
                var button = Ui.Pill(label(value), (_, _) =>
                {
                    choose(value);
                    Build();
                });
                button.Margin = new Thickness(2);
                if (selected(value)) button.SetResourceReference(Control.BackgroundProperty, "WidgetAccent");
                grid.Children.Add(button);
            }
            root.Children.Add(grid);
        }

        Choices(new[] { "coffee", "tea" }, d => UiText.Get("ReminderShort_" + d), d => DrinkCounts.Drink(Current.CupDrink) == d,
            d => UpdateSettings(s => s with { CupDrink = d }), 2);
        Section("CupsGoal");
        Choices(Goals, g => g.ToString(System.Globalization.CultureInfo.CurrentCulture), g => Goal == g, g => UpdateSettings(s => s with { CupGoal = g }), 7);
        Section("CupsQuietAfter");
        Choices(QuietTimes, t => t, t => Current.CupsQuietAfter == t, t => UpdateSettings(s => s with { CupsQuietAfter = t }), 5);
    }
}
