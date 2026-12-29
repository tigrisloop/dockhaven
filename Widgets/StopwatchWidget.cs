using System.Diagnostics;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Stopwatch and countdown in one tile: the tile shows whichever runs, with start/pause and reset; the card picks
/// stopwatch or a countdown length. A finished countdown chimes and shows a message at the top of the screen.
/// The countdown's end lives in <see cref="Countdowns"/>; the display ticks only while something runs and the widget is on screen.
/// </summary>
public sealed class StopwatchWidget : DockWidget
{
    private static readonly int[] CountdownMinutes = [1, 3, 5, 10, 15, 30, 45, 60];
    private static readonly System.Windows.Media.Brush Accent = Ui.Solid("#FF0A84FF");
    private static readonly System.Windows.Media.Brush CountAccent = Ui.Solid("#FFFF9F0A");
    private const string CountdownId = "dock";

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _time;
    private readonly TextBlock _label;
    private readonly ContentControl _playIcon = new() { Focusable = false };
    private readonly Button _reset;
    private readonly DispatcherTimer _tick = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Stopwatch _watch = new();
    private TimeSpan? _countdown; // null: stopwatch mode
    private bool _live = true;
    private readonly Action _changed;
    private readonly System.ComponentModel.PropertyChangedEventHandler _language;

    public StopwatchWidget()
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), MinWidth = 64 };
        _label = Ui.Text("", 10, brushKey: "TextSecondary");
        _time = Ui.Text("0:00.0", 16, FontWeights.Bold);
        _time.FontFeatures();
        text.Children.Add(_label);
        text.Children.Add(_time);
        var play = Ui.IconButton(_playIcon, (_, e) =>
        {
            e.Handled = true;
            StartPause();
        }, UiText.Get("StopwatchStartPause"), 28, 28);
        _reset = Ui.IconButton(Ui.Icon("IconRotate", 12), (_, e) =>
        {
            e.Handled = true;
            Reset();
        }, UiText.Get("StopwatchReset"), 26, 28);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(text);
        row.Children.Add(play);
        row.Children.Add(_reset);
        _tile = Ui.Tile(row, (_, _) => Toggle(), 10);
        _popup = new WidgetPopup(_tile);
        _tick.Tick += (_, _) => Render();
        _language = (_, _) => Render();
        UiText.Current.PropertyChanged += _language;
        _countdown = Countdowns.Find(CountdownId)?.Length; // one that still runs from before
        _changed = () =>
        {
            UpdateTicking();
            Render();
        };
        Countdowns.Changed += _changed; // it can also be paused or reset in the island
        UpdateTicking();
        Render();
    }

    public override string Id => WidgetIds.Stopwatch;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();
    public override void Stop() => _popup.Close();

    public override void Dispose()
    {
        Countdowns.Changed -= _changed;
        UiText.Current.PropertyChanged -= _language;
        base.Dispose();
    }

    public override void SetLive(bool live)
    {
        _live = live;
        UpdateTicking();
        Render();
    }

    private Countdown? Timer => _countdown is { } length ? Countdowns.Get(CountdownId, length, Ring) : null;

    private TimeSpan Shown => Timer?.Remaining ?? _watch.Elapsed;

    private bool Running => Timer?.Running ?? _watch.IsRunning;

    private void StartPause()
    {
        if (Timer is { } timer) timer.Toggle();
        else if (_watch.IsRunning) _watch.Stop();
        else _watch.Start();
        UpdateTicking();
        Render();
    }

    private void Reset()
    {
        Timer?.Reset();
        _watch.Reset();
        UpdateTicking();
        Render();
    }

    private void UpdateTicking()
    {
        _tick.Interval = TimeSpan.FromMilliseconds(_countdown is null ? 100 : 250);
        if (Running && _live) _tick.Start();
        else _tick.Stop();
    }

    private static void Ring()
    {
        SystemSounds.Exclamation.Play();
        Ui.ShowHud("IconTimer", UiText.Get("StopwatchDone"));
    }

    private void Render()
    {
        var shown = Shown;
        if (_countdown is null)
            _time.Text = shown.TotalHours >= 1 ? shown.ToString(@"h\:mm\:ss") : $"{(int)shown.TotalMinutes}:{shown.Seconds:00}.{shown.Milliseconds / 100}";
        else
        {
            // A countdown shows whole seconds, rounded up: it reads 0:01 until the very end.
            var seconds = (int)Math.Ceiling(shown.TotalSeconds - 0.0001);
            _time.Text = seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}" : $"{seconds / 60}:{seconds % 60:00}";
        }
        _label.Text = _countdown is { } length ? UiText.Format("StopwatchCountdownLabel", (int)length.TotalMinutes) : UiText.Get("StopwatchLabel");
        var accent = _countdown is null ? Accent : CountAccent;
        var running = Running;
        if (running) _time.Foreground = accent;
        else _time.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        _playIcon.Content = Ui.Glyph(running ? "GlyphPause" : "GlyphPlay", 12, running ? accent : null);
        _reset.Visibility = (Timer?.Started ?? _watch.Elapsed > TimeSpan.Zero) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Toggle()
    {
        if (_popup.IsOpen)
        {
            _popup.Close();
            return;
        }
        var root = new StackPanel();
        root.Children.Add(Ui.Header(UiText.Get("StopwatchTitle"), () => _popup.Close()));
        var stopwatch = Ui.Pill(UiText.Get("StopwatchMode"), (_, _) => Choose(null), "IconTimer");
        stopwatch.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (_countdown is null) stopwatch.SetResourceReference(Control.BackgroundProperty, "WidgetAccent");
        root.Children.Add(stopwatch);
        var hint = Ui.Text(UiText.Get("StopwatchCountdownHint"), 11, brushKey: "TextSecondary");
        hint.Margin = new Thickness(0, 12, 0, 6);
        root.Children.Add(hint);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(-2, 0, -2, 0) };
        foreach (var minutes in CountdownMinutes)
        {
            var button = Ui.Pill(UiText.Format("FocusMinutes", minutes), (_, _) => Choose(TimeSpan.FromMinutes(minutes)));
            button.Margin = new Thickness(2);
            if (_countdown is { } length && (int)length.TotalMinutes == minutes) button.SetResourceReference(Control.BackgroundProperty, "WidgetAccent");
            grid.Children.Add(button);
        }
        root.Children.Add(grid);
        _popup.SetContent(root, 300);
        _popup.Toggle();
    }

    /// <summary>Switches to the stopwatch (null) or a countdown of the given length; a countdown starts at once.</summary>
    private void Choose(TimeSpan? countdown)
    {
        Countdowns.Find(CountdownId)?.Reset();
        _countdown = countdown;
        _watch.Reset();
        Timer?.Start();
        UpdateTicking();
        Render();
        _popup.Close();
    }
}
