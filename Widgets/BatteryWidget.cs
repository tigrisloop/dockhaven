using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.DesktopWidgets;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven.Widgets;

/// <summary>Battery charge as a ring with the percent inside (a bolt under it while charging); a click opens the battery's own card.</summary>
public sealed class BatteryWidget : DockWidget
{
    private static readonly System.Windows.Media.Brush Green = Ui.Solid("#FF30D158");
    private static readonly System.Windows.Media.Brush Yellow = Ui.Solid("#FFFFD60A");
    private static readonly System.Windows.Media.Brush Red = Ui.Solid("#FFFF453A");

    private readonly Button _tile;
    private readonly RingGauge _ring;
    private readonly TextBlock _percent;
    private readonly FrameworkElement _bolt;
    private readonly DispatcherTimer _timer;
    private readonly WidgetPopup _popup;
    private BatteryStatus.State? _state;
    private string _last = "";
    // The card shows the health view, not the charge: the half-minute refresh leaves it alone.
    private bool _health;
    // The report being read for this card: cancelling it ends powercfg and deletes its file.
    private CancellationTokenSource? _healthRead;
    private Button? _healthButton;
    private readonly Func<BatteryStatus.State?> _readState;
    private readonly string? _reportFolder;
    private readonly Func<ProcessStartInfo, CancellationToken, Task<int>>? _run;

    public BatteryWidget() : this(BatteryStatus.Read) { }

    /// <summary>The tests give their own battery, report folder (null: the temporary folder) and powercfg.</summary>
    internal BatteryWidget(Func<BatteryStatus.State?> readState, string? reportFolder = null, Func<ProcessStartInfo, CancellationToken, Task<int>>? run = null)
    {
        (_readState, _reportFolder, _run) = (readState, reportFolder, run);
        _ring = new RingGauge { Width = 34, Height = 34, Thickness = 3.5, TrackBrush = Ui.Solid("#47808080"), Stroke = Green };
        _percent = Ui.Text("", 11.5, FontWeights.Bold);
        _percent.HorizontalAlignment = HorizontalAlignment.Center;
        _bolt = Ui.Glyph("GlyphBolt", 7, Green);
        _bolt.HorizontalAlignment = HorizontalAlignment.Center;
        _bolt.Margin = new Thickness(0, -1, 0, 0);
        _bolt.Visibility = Visibility.Collapsed;
        var inside = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        inside.Children.Add(_percent);
        inside.Children.Add(_bolt);
        var face = new Grid { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        face.Children.Add(_ring);
        face.Children.Add(inside);
        _tile = Ui.Tile(face, (_, _) => TogglePopup(), horizontalPadding: 0);
        _popup = new WidgetPopup(_tile);
        _popup.Closed += (_, _) => CancelHealth();
        _tile.SetResourceReference(FrameworkElement.WidthProperty, "WidgetTileHeight");
        _tile.Visibility = Visibility.Collapsed;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += (_, _) => Update();
        UiText.Current.PropertyChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        _last = "";
        Update();
    }

    public override void Dispose()
    {
        UiText.Current.PropertyChanged -= OnLanguageChanged; // the language object outlives every widget
        base.Dispose();
    }

    public override string Id => WidgetIds.Battery;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        Update();
        _timer.Start();
    }

    public override void Stop()
    {
        _timer.Stop();
        CancelHealth();
        _popup.Close();
    }

    public override void SetLive(bool live)
    {
        if (!live)
        {
            _timer.Stop();
            return;
        }
        Update();
        _timer.Start();
    }

    private void Update()
    {
        var state = _state = _readState();
        var signature = state is null ? "none" : $"{state.Percent}{state.Charging}{state.OnAc}{state.Remaining?.TotalMinutes:0}";
        if (signature == _last) return;
        _last = signature;
        var visible = state is not null;
        if ((_tile.Visibility == Visibility.Visible) != visible)
        {
            _tile.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            RaiseLayoutChanged();
        }
        if (_popup.IsOpen && !_health) BuildPopup();
        if (state is null) return;
        var color = state.Percent <= 15 && !state.OnAc ? Red : state.Percent <= 30 && !state.OnAc ? Yellow : Green;
        _ring.Stroke = color;
        _ring.Value = state.Percent;
        _ring.InvalidateVisual();
        _percent.Text = state.Percent.ToString(CultureInfo.InvariantCulture);
        _bolt.Visibility = state.Charging || state.OnAc ? Visibility.Visible : Visibility.Collapsed;
    }

    private static System.Windows.Media.Brush ColorFor(BatteryStatus.State state) =>
        state.Percent <= 15 && !state.OnAc ? Red : state.Percent <= 30 && !state.OnAc ? Yellow : Green;

    private void TogglePopup()
    {
        if (!_popup.IsOpen) PrepareCard();
        _popup.Toggle();
    }

    /// <summary>What happens before the card opens.</summary>
    internal void PrepareCard()
    {
        _health = false;
        _last = "";
        Update();
        BuildPopup();
        // A report left behind by a crash; off the UI thread, and only when the card is used.
        _ = Task.Run(() => BatteryReport.DeleteLeftOvers(_reportFolder));
    }

    /// <summary>The battery's card: a large ring, where the power comes from, the time left and a way to the settings.</summary>
    private void BuildPopup()
    {
        _healthButton = null;
        var root = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var close = Ui.IconButton(Ui.Icon("IconClose", 12, brushKey: "TextSecondary"), (_, _) => _popup.Close(), UiText.Get("Close"));
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(Ui.Text(UiText.Get("BatteryTitle"), 14, FontWeights.SemiBold));
        root.Children.Add(header);

        if (_state is not { } state)
        {
            root.Children.Add(Ui.Text(UiText.Get("BatteryNone"), 12, brushKey: "TextSecondary"));
            _popup.SetContent(root, 280);
            return;
        }

        var color = ColorFor(state);
        var ring = new RingGauge { Width = 72, Height = 72, Thickness = 6, TrackBrush = Ui.Solid("#47808080"), Stroke = color, Value = state.Percent };
        var percent = Ui.Text(UiText.Percent(state.Percent), 17, FontWeights.Bold);
        percent.HorizontalAlignment = HorizontalAlignment.Center;
        percent.VerticalAlignment = VerticalAlignment.Center;
        var face = new Grid { Width = 72, Height = 72 };
        face.Children.Add(ring);
        face.Children.Add(percent);

        var source = state.Charging ? UiText.Get("BatteryCharging")
            : state.OnAc ? (state.Percent >= 100 ? UiText.Get("BatteryFull") : UiText.Get("BatteryPlugged"))
            : UiText.Get("BatteryOnBattery");
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        var sourceRow = new StackPanel { Orientation = Orientation.Horizontal };
        if (state.Charging || state.OnAc)
        {
            var bolt = Ui.Glyph("GlyphBolt", 10, Green);
            bolt.Margin = new Thickness(0, 0, 6, 0);
            bolt.VerticalAlignment = VerticalAlignment.Center;
            sourceRow.Children.Add(bolt);
        }
        sourceRow.Children.Add(Ui.Text(source, 13.5, FontWeights.SemiBold));
        info.Children.Add(sourceRow);
        if (!state.OnAc)
        {
            var left = state.Remaining is { } r ? UiText.Format("BatteryLeft", (int)r.TotalHours, r.Minutes) : UiText.Get("BatteryEstimating");
            var leftText = Ui.Text(left, 12, brushKey: "TextSecondary");
            leftText.Margin = new Thickness(0, 3, 0, 0);
            info.Children.Add(leftText);
        }
        if (state.Saver)
        {
            var saver = Ui.Text(UiText.Get("BatterySaverOn"), 12, FontWeights.SemiBold, brush: Yellow);
            saver.Margin = new Thickness(0, 3, 0, 0);
            info.Children.Add(saver);
        }
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        top.Children.Add(face);
        top.Children.Add(info);
        root.Children.Add(top);

        var settings = new Button { Content = UiText.Get("BatterySettings"), HorizontalAlignment = HorizontalAlignment.Left };
        settings.SetResourceReference(FrameworkElement.StyleProperty, "WidgetPillButton");
        settings.Click += (_, _) =>
        {
            _popup.Close();
            Ui.Open("ms-settings:batterysaver");
        };
        var health = new Button { Content = UiText.Get("BatteryHealthTitle"), HorizontalAlignment = HorizontalAlignment.Left };
        health.SetResourceReference(FrameworkElement.StyleProperty, "WidgetPillButton");
        health.Click += (_, _) => ShowHealth(health);
        _healthButton = health;
        var buttons = new WrapPanel();
        settings.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(settings);
        buttons.Children.Add(health);
        root.Children.Add(buttons);
        _popup.SetContent(root, 300);
    }

    /// <summary>Turns the card into the health view; the report is asked for now and only now.</summary>
    private async void ShowHealth(Button pressed)
    {
        CancelHealth();
        var read = _healthRead = new CancellationTokenSource();
        _health = true;
        var focused = pressed.IsKeyboardFocused;
        var status = BatteryHealthView.Wrapped("", 12, "TextSecondary");
        var (back, body) = SetHealth(status);
        if (focused) FocusLater(back);
        ScreenReader.Announce(status, UiText.Get("BatteryHealthReading"), polite: true);
        // On a pool thread: listing the temporary folder and starting a program can take a while.
        var report = await Task.Run(() => BatteryReport.ReadAsync(_reportFolder, _run, cancel: read.Token));
        // Closed, left or asked again while Windows was writing.
        if (_healthRead != read) return;
        if (report is null)
        {
            ScreenReader.Announce(status, UiText.Get("BatteryHealthFailed"), polite: true);
            return;
        }
        body.Content = BatteryHealthView.Build(report);
        // The line stays in the card, out of sight, so that a screen reader hears that the result is there.
        status.Height = 1;
        status.Opacity = 0;
        ScreenReader.Announce(status, BatteryHealthView.Summary(report), polite: true);
    }

    private void CancelHealth()
    {
        _healthRead?.Cancel();
        _healthRead = null;
    }

    /// <summary>After the new content is in the card's window; before that it cannot take the focus.</summary>
    private static void FocusLater(Button button) => button.Dispatcher.BeginInvoke(() => button.Focus(), DispatcherPriority.Input);

    /// <summary>The health view's header over <paramref name="status"/>; the report goes into the scroll area under it.</summary>
    private (Button Back, ScrollViewer Body) SetHealth(TextBlock status)
    {
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var back = Ui.IconButton(Ui.Icon("IconChevronLeft", 12, brushKey: "TextSecondary"), (sender, _) =>
        {
            var focused = ((Button)sender).IsKeyboardFocused;
            CancelHealth();
            _health = false;
            BuildPopup();
            if (focused && _healthButton is { } health) FocusLater(health);
        }, UiText.Get("FolderBack"));
        back.Margin = new Thickness(0, 0, 6, 0);
        var close = Ui.IconButton(Ui.Icon("IconClose", 12, brushKey: "TextSecondary"), (_, _) => _popup.Close(), UiText.Get("Close"));
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(back);
        header.Children.Add(close);
        header.Children.Add(Ui.Text(UiText.Get("BatteryHealthTitle"), 14, FontWeights.SemiBold));
        var root = new StackPanel();
        root.Children.Add(header);
        root.Children.Add(status);
        var body = new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(body);
        _popup.SetContent(root, 300);
        return (back, body);
    }
}
