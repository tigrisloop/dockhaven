using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// Screen time: each program's time on one day and in the seven days up to it, and its daily limit. The figures are read when
/// the window comes to the front; it has no timer.
/// </summary>
internal sealed class ScreenTimeWindow : Window
{
    private static readonly int[] Limits = [0, 15, 30, 45, 60, 90, 120, 180, 240, 300];
    private static ScreenTimeWindow? _open;

    internal sealed record Row(string App, double Day, double Week, ComboBox Limit);

    private readonly ScreenTimeStore _store;
    private readonly Func<DateOnly> _today;
    private readonly StackPanel _list = new();
    private readonly TextBlock _totals = Text(""), _status = Text("");
    private bool _filling;

    internal List<Row> Rows { get; } = [];
    internal ComboBox Days { get; } = new() { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };

    internal static void Open()
    {
        if (_open is null)
        {
            var app = Application.Current as App;
            _open = new ScreenTimeWindow(ScreenTimeStore.Shared, () => DateOnly.FromDateTime(DateTime.Now));
            _open.Activated += (_, _) =>
            {
                // Not for the click that brings the window up: new rows would take the box from under the mouse.
                if (Mouse.LeftButton == MouseButtonState.Pressed) return;
                app?.SampleScreenTime();
                _open?.Fill();
            };
            _open.Closed += (_, _) => _open = null;
            _open.Show();
        }
        _open.WindowState = WindowState.Normal;
        _open.Activate();
    }

    internal ScreenTimeWindow(ScreenTimeStore store, Func<DateOnly> today)
    {
        (_store, _today) = (store, today);
        Title = UiText.Get("SetPage_ScreenTime");
        Width = 640;
        Height = 480;
        MinWidth = 560;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FlowDirection = UiText.Current.FlowDirection;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");

        AutomationProperties.SetName(Days, UiText.Get("ScreenTimeDay"));
        Days.SelectionChanged += (_, _) => { if (!_filling) ShowRows(); };

        var clear = new Button { Content = UiText.Get("ScreenTimeClear"), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(clear, UiText.Get("ScreenTimeClear"));
        clear.Click += (_, _) =>
        {
            var cleared = _store.Clear();
            _status.Text = UiText.Get(cleared ? "ScreenTimeCleared" : "ScreenTimeClearFailed");
            Fill();
        };

        var top = new StackPanel();
        top.Children.Add(Days);
        _totals.Margin = new Thickness(0, 8, 0, 8);
        top.Children.Add(_totals);
        top.Children.Add(Line(Text(UiText.Get("ScreenTimeApp")), Text(UiText.Get("ScreenTimeOnDay")), Text(UiText.Get("ScreenTimeWeek")),
            Text(UiText.Get("ScreenTimeLimit"))));
        var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(clear);
        bottom.Children.Add(_status);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Fill();
    }

    /// <summary>The days to choose from (today and every recorded earlier one), keeping the choice, and then the rows.</summary>
    private void Fill()
    {
        var today = _today();
        _store.Expire(today);
        var chosen = (Days.SelectedItem as ComboBoxItem)?.Tag as DateOnly?;
        _filling = true;
        Days.Items.Clear();
        Days.Items.Add(new ComboBoxItem { Content = UiText.Get("ScreenTimeToday"), Tag = today });
        foreach (var day in _store.Days().Where(day => day < today).OrderDescending())
            Days.Items.Add(new ComboBoxItem { Content = day.ToDateTime(default).ToString("D", CultureInfo.CurrentCulture), Tag = day });
        Days.SelectedItem = Days.Items.Cast<ComboBoxItem>().FirstOrDefault(item => (DateOnly)item.Tag == chosen) ?? Days.Items[0];
        _filling = false;
        ShowRows();
    }

    private void ShowRows()
    {
        var day = (DateOnly)((ComboBoxItem)Days.SelectedItem).Tag;
        var onDay = _store.Totals(day, day);
        var week = _store.Totals(day.AddDays(-6), day);
        _list.Children.Clear();
        Rows.Clear();
        foreach (var app in week.Keys.Union(_store.Limits.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(app => onDay.GetValueOrDefault(app)).ThenByDescending(app => week.GetValueOrDefault(app))
            .ThenBy(app => app, StringComparer.CurrentCultureIgnoreCase).ToList())
        {
            var row = new Row(app, onDay.GetValueOrDefault(app), week.GetValueOrDefault(app), LimitBox(app));
            Rows.Add(row);
            var name = Text(app);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.TextWrapping = TextWrapping.NoWrap;
            name.ToolTip = app;
            _list.Children.Add(Line(name, Text(ScreenTime.Duration(row.Day)), Text(ScreenTime.Duration(row.Week)), row.Limit));
        }
        if (Rows.Count == 0) _list.Children.Add(Text(UiText.Get("ScreenTimeEmpty")));
        _totals.Text = UiText.Format("ScreenTimeTotals", ScreenTime.Duration(onDay.Values.Sum()), ScreenTime.Duration(week.Values.Sum()));
    }

    private ComboBox LimitBox(string app)
    {
        var box = new ComboBox { MinWidth = 0, Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(box, UiText.Format("ScreenTimeLimitFor", app));
        var current = _store.Limit(app);
        foreach (var minutes in Limits.Append(current).Distinct().Order())
            box.Items.Add(new ComboBoxItem { Content = minutes == 0 ? UiText.Get("ScreenTimeNoLimit") : ScreenTime.Duration(minutes * 60), Tag = minutes });
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(item => (int)item.Tag == current);
        box.SelectionChanged += (_, _) =>
        {
            _store.SetLimit(app, (int)((ComboBoxItem)box.SelectedItem).Tag);
            _store.Save(_today());
        };
        return box;
    }

    private static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private static Grid Line(params FrameworkElement[] cells)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        double[] widths = [0, 100, 110, 150];
        for (var i = 0; i < cells.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[i]) });
            cells[i].Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
        return grid;
    }
}
