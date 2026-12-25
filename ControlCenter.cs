using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Dockhaven.Services.Widgets;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// Control center: Wi-Fi, Bluetooth, power mode, volume, brightness and battery in one panel on
/// the right edge, plus shortcuts (screen snip, lock, settings).
/// </summary>
public sealed partial class ControlCenter : EdgePanel
{
    private const double Gap = 8;
    private static ControlCenter? _shared;
    private static readonly Brush On = Ui.Solid("#FF0A84FF");
    private static readonly Brush Off = Ui.Solid("#FF5A5A5E");

    public static ControlCenter Shared => _shared ??= new ControlCenter();
    public static bool IsCreated => _shared is not null;

    /// <summary>Opens Dockhaven's own settings (supplied by the main window).</summary>
    public static Action OpenAppSettings { get; set; } = () => { };

    private readonly AudioEndpoint _audio = new();
    private readonly RadioControls _radios = new();
    private readonly DispatcherTimer _brightnessDelay = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private Task? _radiosReady;
    private bool _builtWithRadios;
    private int _pendingBrightness = -1;
    private Task _brightnessWrite = Task.CompletedTask;
    private Slider? _volumeSlider;
    private AudioEndpoint.State? _shownVolume;
    private bool _movingVolume;
    private string? _loggedVolumeProblem;

    private ControlCenter() : base(340, "Dockhaven Control Center")
    {
        KeepAwake.Changed += () => Dispatcher.InvokeAsync(Refresh);
        _radios.Changed += (_, _) => Dispatcher.InvokeAsync(Refresh);
        _brightnessDelay.Tick += (_, _) =>
        {
            _brightnessDelay.Stop();
            if (_pendingBrightness >= 0) _brightnessWrite = Brightness.SetAsync(_pendingBrightness);
        };
    }

    /// <summary>
    /// Reads brightness (and the radios the first time) in the background and redraws once, after
    /// the panel has finished sliding in, and only if something changed.
    /// </summary>
    protected override async void OnOpened()
    {
        var shown = Brightness.Current;
        _radiosReady ??= _radios.InitializeAsync();
        var work = new List<Task> { Brightness.RefreshAsync(), Task.Delay(480), _radiosReady };
        try { await Task.WhenAll(work); }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Control center refresh failed: {0}", ex.Message);
            return;
        }
        // The volume is read again on every opening (off the window thread): what was shown may be out of date.
        AudioEndpoint.State? volume;
        try { volume = await AudioEndpoint.ReadInBackgroundAsync(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException) { volume = _shownVolume; }
        if (!_builtWithRadios || Brightness.Current != shown || volume != _shownVolume) Refresh();
    }

    /// <summary>
    /// Reads what the panel shows (brightness, the radios) ahead of time, when the pointer comes onto the button: the
    /// panel then opens complete instead of growing a row a moment later.
    /// </summary>
    public static void Prepare()
    {
        if (!Brightness.Known) _ = Brightness.RefreshAsync();
        Shared._radiosReady ??= Shared._radios.InitializeAsync();
    }

    /// <summary>The volume keys (or another app) changed the volume: the open panel's slider follows.</summary>
    public static void VolumeChanged(float level, bool muted)
    {
        if (_shared is not { IsOpen: true, _volumeSlider: { } slider } panel || slider.IsMouseCaptureWithin) return;
        if (panel._shownVolume is { } shown && shown.Muted != muted)
        {
            panel.Refresh(); // the mute icon changes too
            return;
        }
        panel._movingVolume = true;
        slider.Value = level * 100;
        panel._movingVolume = false;
        if (panel._shownVolume is { } was) panel._shownVolume = was with { Volume = level };
    }

    /// <summary>Redraws while open, but never under a slider being dragged (that would drop the drag).</summary>
    private void Refresh()
    {
        if (!IsOpen || _menu?.IsOpen == true) return;
        if (_passwordBox is { IsKeyboardFocusWithin: true }) return; // a password being typed is never wiped away
        if (Mouse.Captured is DependencyObject held && Cards.IsAncestorOf(held))
        {
            Mouse.Captured.LostMouseCapture += Later;
            return;
        }
        Rebuild();

        void Later(object sender, MouseEventArgs e)
        {
            ((IInputElement)sender).LostMouseCapture -= Later;
            Dispatcher.BeginInvoke(Refresh, DispatcherPriority.Background);
        }
    }

    protected override void Build()
    {
        Cards.Children.Clear();
        _builtWithRadios = _radiosReady?.IsCompleted == true;
        Cards.Children.Add(Keyed("top", Tiles(_radios.HasWifi, _radios.HasBluetooth)));
        if (_showNetworks) Cards.Children.Add(Keyed("networks", NetworksCard()));
        if (_showBluetooth) Cards.Children.Add(Keyed("bluetooth", BluetoothCard()));

        var cards = new Dictionary<string, FrameworkElement> { ["volume"] = VolumeCard() };
        var battery = BatteryStatus.Read();
        // Not read yet on a laptop (its screen has a brightness): the row keeps its place from the start, so the
        // panel does not jump when the level arrives.
        var level = _brightnessDelay.IsEnabled || !_brightnessWrite.IsCompleted
            ? _pendingBrightness : Brightness.Current ?? (!Brightness.Known && battery is not null ? 100 : null);
        if (level is { } shownLevel) cards["brightness"] = BrightnessCard(shownLevel);
        if (battery is { } state) cards["battery"] = BatteryCard(state);
        cards["keepawake"] = KeepAwakeCard();
        cards["shortcuts"] = Shortcuts();
        // The user's order. Editing it shows one short row per card, the hidden ones last, so the whole list is in view.
        var layout = Layout();
        string[] present = [.. cards.Keys];
        var (shown, hidden) = ControlCenterLayout.Arrange(layout, present);
        foreach (var key in shown) Cards.Children.Add(Keyed(key, _editing ? EditRow(key, layout, present, shown, hidden: false) : cards[key]));
        if (_editing) foreach (var key in hidden) Cards.Children.Add(Keyed(key, EditRow(key, layout, present, shown, hidden: true)));
        Cards.Children.Add(Keyed("edit", EditLink()));
    }

    // ---- Layout: edit mode (order and hide) ------------------------------------------------

    /// <summary>The saved layout and how to save it (supplied by the main window, like <see cref="OpenAppSettings"/>).</summary>
    public static Func<ControlCenterLayout?> LayoutSource { get; set; } = () => null;
    public static Action<ControlCenterLayout> SaveLayout { get; set; } = _ => { };
    private ControlCenterLayout? Layout() => LayoutSource();
    private bool _editing;

    private static string CardName(string key) => UiText.Get("CcCard_" + key);

    private FrameworkElement EditLink()
    {
        var link = new Button { Content = _editing ? UiText.Get("CcEditDone") : UiText.Get("CcEditLayout"), HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(12, 4, 12, 4) };
        link.SetResourceReference(StyleProperty, "WidgetPillButton");
        System.Windows.Automation.AutomationProperties.SetName(link, (string)link.Content);
        link.Click += (_, _) =>
        {
            _editing = !_editing;
            CloseLists();
            Refresh();
        };
        var host = new Grid { Width = CardWidth };
        host.Children.Add(link);
        return host;
    }

    /// <summary>One card in the layout editor: its name, with up, down and hide, or with show when it is hidden.</summary>
    private FrameworkElement EditRow(string key, ControlCenterLayout? layout, string[] present, IReadOnlyList<string> shown, bool hidden)
    {
        var row = new DockPanel();
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(bar, Dock.Right);
        row.Children.Add(bar);
        void Add(string icon, string name, string spoken, Func<ControlCenterLayout> change, bool enabled = true)
        {
            var button = Ui.IconButton(Ui.Icon(icon, 12), (_, _) => { SaveLayout(change()); Refresh(); }, name, 30, 28);
            button.IsEnabled = enabled;
            if (!enabled) button.Opacity = 0.35;
            System.Windows.Automation.AutomationProperties.SetName(button, spoken);
            bar.Children.Add(button);
        }
        var name = Ui.Text(CardName(key), 12.5, FontWeights.SemiBold, hidden ? "TextSecondary" : "TextPrimary");
        row.Children.Add(name);
        if (hidden) Add("IconPlus", UiText.Format("CcShowCard", CardName(key)), UiText.Format("CcShowCard", CardName(key)), () => ControlCenterLayout.SetHidden(layout, present, key, false));
        else
        {
            var at = shown.ToList().IndexOf(key);
            Add("IconArrowUp", UiText.Get("CcMoveUp"), CardName(key) + ": " + UiText.Get("CcMoveUp"), () => ControlCenterLayout.Move(layout, present, key, -1), at > 0);
            Add("IconArrowDown", UiText.Get("CcMoveDown"), CardName(key) + ": " + UiText.Get("CcMoveDown"), () => ControlCenterLayout.Move(layout, present, key, +1), at < shown.Count - 1);
            // Shortcuts holds the way back to the settings and cannot be hidden; its button stays, greyed, so the columns line up.
            Add("IconClose", UiText.Get("CcHideCard"), CardName(key) + ": " + UiText.Get("CcHideCard"), () => ControlCenterLayout.SetHidden(layout, present, key, true), key != ControlCenterLayout.Pinned);
        }
        return Glass(row, new Thickness(16, 6, 8, 6), 16);
    }

    private static FrameworkElement Keyed(string key, FrameworkElement card)
    {
        Spaced(card).Tag = key;
        return card;
    }

    // ---- Connectivity and tiles ------------------------------------------------------------

    /// <summary>
    /// The tiles at the top, all one size in two columns: what this PC has of Wi-Fi and Bluetooth (the network alone when it has neither),
    /// then power, notifications, quiet mode and Standby.
    /// </summary>
    private FrameworkElement Tiles(bool hasWifi, bool hasBluetooth)
    {
        var tiles = new List<FrameworkElement>();
        if (hasWifi)
        {
            var on = _radios.WifiOn;
            if (!on) _showNetworks = false;
            var network = on ? (RadioControls.IsOnWifi() ? RadioControls.CurrentNetworkName() : null) ?? UiText.Get("QcNotConnected") : UiText.Get("QcOff");
            tiles.Add(Tile(on ? "IconWifi" : "IconWifiOff", "Wi-Fi", network, on, on ? ToggleNetworks : null, () => _radios.ToggleWifiAsync(), _showNetworks, UiText.Get("WifiShowNetworks")));
        }
        if (hasBluetooth)
        {
            var on = _radios.BluetoothOn;
            if (!on)
            {
                _showBluetooth = false;
                StopBluetoothSearch(); // the scan has nothing to look for with the radio off
            }
            tiles.Add(Tile(on ? "IconBluetooth" : "IconBluetoothOff", "Bluetooth", UiText.Get(on ? "QcOn" : "QcOff"), on, on ? ToggleBluetoothList : null, () => _radios.ToggleBluetoothAsync(), _showBluetooth, UiText.Get("CcBluetoothDevices")));
        }
        if (tiles.Count == 0)
            tiles.Add(Tile(RadioControls.IsOnWifi() ? "IconWifi" : "IconGlobe", UiText.Get("CcNetwork"), RadioControls.CurrentNetworkName() ?? UiText.Get("QcNotConnected"), true, ToggleNetworks, null, _showNetworks, UiText.Get("WifiShowNetworks")));
        tiles.AddRange([PowerTile(), NotificationsTile(), QuietTile(), StandbyTile()]);

        var grid = new Grid { Width = CardWidth };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < tiles.Count; i++)
        {
            var (row, column, wide) = ControlCenterLayout.Cell(i, tiles.Count);
            if (row >= grid.RowDefinitions.Count) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(tiles[i], row);
            Grid.SetColumn(tiles[i], column * 2);
            if (wide) Grid.SetColumnSpan(tiles[i], 3);
            if (row > 0) tiles[i].Margin = new Thickness(0, Gap, 0, 0);
            grid.Children.Add(tiles[i]);
        }
        return grid;
    }

    /// <summary>
    /// One tile: a round icon, a name and what it is now. <paramref name="click"/> runs on the tile; with <paramref name="toggle"/> too (a
    /// radio) the round icon switches it and the rest opens its list, and with only a toggle the whole tile switches. A chevron marks a list.
    /// </summary>
    private Border Tile(string iconKey, string title, string status, bool on, Action? click, Func<Task<bool>>? toggle = null, bool expanded = false, string? listName = null)
    {
        var circle = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = on ? On : Off, Child = Centered(Ui.Icon(iconKey, 15, Ui.White, null)), Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        // Long texts (German, Russian…) take a second line and the tile beside grows with them; one long word is drawn a little smaller.
        var name = Ui.Text(title, 12.5, FontWeights.SemiBold);
        text.Children.Add(title.Contains(' ') ? TwoLines(name, 40) : new Viewbox { Child = name, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
        text.Children.Add(OwnDirection(TwoLines(Ui.Text(status, 11, brushKey: "TextSecondary"), 34)));
        var row = new DockPanel();
        DockPanel.SetDock(circle, Dock.Left);
        row.Children.Add(circle);
        if (listName is not null && click is not null)
        {
            var chevron = Chevron(expanded);
            DockPanel.SetDock(chevron, Dock.Right);
            row.Children.Add(chevron);
        }
        row.Children.Add(text);
        var tile = Glass(row, new Thickness(10), 16, double.NaN);
        tile.ToolTip = $"{title}\n{status}";
        System.Windows.Automation.AutomationProperties.SetName(tile, $"{title}, {status}");
        if (toggle is not null) Clickable(click is null ? tile : circle, $"{title}, {status}", () => _ = ToggleAsync());
        if (click is not null) Clickable(tile, listName is null ? $"{title}, {status}" : $"{title}, {status}, {listName}", click);
        return tile;

        async Task ToggleAsync()
        {
            if (!await toggle()) Ui.ShowHud(iconKey, UiText.Get("QcRadioDenied"));
            Refresh();
        }
    }

    private static TextBlock TwoLines(TextBlock text, double maxHeight)
    {
        text.TextWrapping = TextWrapping.WrapWithOverflow;
        text.MaxHeight = maxHeight;
        return text;
    }

    /// <summary>A device's or network's own name reads in its own direction: "Speakers (Realtek)" keeps its last bracket at the end in Arabic.</summary>
    private static TextBlock OwnDirection(TextBlock text)
    {
        text.FlowDirection = Lyrics.IsRightToLeft(text.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        text.HorizontalAlignment = HorizontalAlignment.Left; // beside its icon, whichever side that is on
        return text;
    }

    /// <summary>Points at the list a row opens; turned down while the list is open.</summary>
    private static FrameworkElement Chevron(bool expanded)
    {
        var chevron = Ui.Icon("IconChevronRight", 10, brushKey: "TextSecondary");
        chevron.Margin = new Thickness(6, 0, 2, 0);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        if (expanded) chevron.RenderTransform = new RotateTransform(90);
        return chevron;
    }

    /// <summary>A click, Enter and Space all run <paramref name="action"/>; the screen reader reads <paramref name="name"/>.</summary>
    private static void Clickable(FrameworkElement element, string name, Action action)
    {
        element.Cursor = Cursors.Hand;
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            action();
        };
        ScreenReader.Press(element, () => name, action);
    }

    /// <summary>The menu open now (power mode, keep awake): a click in it is not a click outside the panel.</summary>
    private ContextMenu? _menu;
    protected override bool IsMouseOverOwnedPopup => _menu is { IsOpen: true, IsMouseOver: true };

    private void OpenMenu(ContextMenu menu)
    {
        _menu = menu;
        menu.FlowDirection = UiText.Current.FlowDirection;
        menu.Closed += (_, _) => { if (_menu == menu) _menu = null; };
        menu.IsOpen = true;
    }

    private FrameworkElement PowerTile()
    {
        var mode = PowerMode.Read();
        var title = UiText.Get("CcPowerMode");
        var name = PowerModeName(mode);
        Border? tile = null;
        tile = Tile("IconGauge", title, name, mode is not null, mode is null ? null : OpenModes);
        return tile;

        void OpenModes()
        {
            var current = PowerMode.Read();
            var menu = new ContextMenu { PlacementTarget = tile, Placement = PlacementMode.Bottom };
            foreach (var choice in Enum.GetValues<PowerMode.Mode>())
            {
                var item = new MenuItem { Header = PowerModeName(choice), IsCheckable = true, IsChecked = choice == current };
                item.Click += (_, _) =>
                {
                    if (choice != current && (!PowerMode.Set(choice) || PowerMode.Read() != choice))
                        Ui.ShowHud("IconGauge", UiText.Get("QcPowerModeDenied"));
                    Dispatcher.InvokeAsync(Refresh);
                };
                menu.Items.Add(item);
            }
            OpenMenu(menu);
        }
    }

    private static string PowerModeName(PowerMode.Mode? mode) => mode switch
    {
        PowerMode.Mode.Efficiency => UiText.Get("CcModeEfficiency"),
        PowerMode.Mode.Performance => UiText.Get("CcModePerformance"),
        PowerMode.Mode.Balanced => UiText.Get("CcModeBalanced"),
        _ => "—"
    };

    private FrameworkElement QuietTile()
    {
        var options = NotificationCenter.Settings();
        return Tile("IconMoon", UiText.Get("QuietTitle"), QuietMode.Status(options), options.QuietMode, () =>
        {
            QuietMode.Toggle(announce: false);
            Dispatcher.BeginInvoke(Refresh, DispatcherPriority.Background);
        });
    }

    private FrameworkElement StandbyTile() => Tile("IconMonitor", UiText.Get("StandbyTitle"), UiText.Get("ControlStandbyStatus"), false, () =>
    {
        // At once: a panel still sliding away would lie over the Standby screen.
        Close(animated: false);
        StandbyWindow.OpenByPerson();
    });

    private FrameworkElement NotificationsTile() => Tile("IconBell", UiText.Get("NotificationsTitle"), NotificationFeed.Shared.Items.Count == 0 ? UiText.Get("ControlNotificationsNone") : NotificationsWidget.StatusText(),
        NotificationFeed.Shared.UnreadCount > 0, () => NotificationCenter.Shared.Toggle());

    // ---- Sliders ---------------------------------------------------------------------------

    private FrameworkElement VolumeCard()
    {
        var state = _audio.Read();
        _shownVolume = state;
        if (_audio.LastProblem is { } problem && problem != _loggedVolumeProblem)
        {
            _loggedVolumeProblem = problem;
            AppLog.Write($"Ses düzeyi okunamadı: {problem}");
        }
        var muted = state?.Muted == true;
        var mute = Ui.IconButton(Ui.Icon(muted ? "IconVolumeMute" : "IconVolume", 15), (_, _) =>
        {
            _audio.SetMute(!muted);
            Rebuild();
        }, UiText.Get("CcMute"), 30, 30);
        var slider = Slider(state is null ? 0 : state.Volume * 100, state is not null, value =>
        {
            if (_movingVolume) return;
            _audio.SetVolume((float)(value / 100));
            if (_shownVolume is { } was) _shownVolume = was with { Volume = (float)(value / 100), Muted = value > 0 ? false : was.Muted };
        });
        _volumeSlider = slider;
        return SliderCard(UiText.Get("CcVolume"), mute, slider, OutputPicker());
    }

    private bool _showOutputs;
    private string? _outputMessage;

    private void ToggleOutputs()
    {
        var open = !_showOutputs;
        CloseLists();
        _showOutputs = open;
        Rebuild();
    }

    /// <summary>Only one list is open at a time (Wi-Fi networks, Bluetooth devices, sound outputs).</summary>
    private void CloseLists()
    {
        _showNetworks = _showBluetooth = _showOutputs = false;
        _outputMessage = null;
        StopBluetoothSearch();
    }

    /// <summary>
    /// The row under the volume: the output in use with a chevron; open, every output with a tick at the current one. The list is part of
    /// the panel, not a menu over it, and is read again with every redraw, so a headset plugged in a moment ago is there. With no output to
    /// show, the row says so and opens Windows' own sound settings.
    /// </summary>
    private FrameworkElement OutputPicker()
    {
        var outputs = AudioOutputs.List(out var problem);
        var used = outputs.FirstOrDefault(output => output.IsDefault);
        var current = used?.Name ?? UiText.Get(problem is not null ? "ControlOutputListFailed" : outputs.Count == 0 ? "AudioOutputNone" : "AudioOutputChoose");
        var column = new StackPanel { Margin = new Thickness(-8, 4, -8, 0) };
        column.Children.Add(OutputRow(current, used?.Headphones == true, Chevron(_showOutputs), $"{UiText.Get("AudioOutputChoose")}: {current}", outputs.Count == 0 ? OpenSoundSettings : ToggleOutputs));
        if (!_showOutputs || outputs.Count == 0) return column;
        var rule = new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4) };
        rule.SetResourceReference(Border.BackgroundProperty, "PanelTileStroke");
        column.Children.Add(rule);
        foreach (var output in outputs)
        {
            var tick = output.IsDefault ? Ui.Icon("IconCheck", 12, On, null, 2.2) : null;
            column.Children.Add(OutputRow(output.Name, output.Headphones, tick, output.Name, () => ChooseOutput(output), output.IsDefault));
        }
        if (_outputMessage is null) return column;
        var message = Note(_outputMessage, error: true);
        message.Margin = new Thickness(8, 4, 8, 2);
        column.Children.Add(message);
        var settings = Ui.Pill(UiText.Get("ControlSoundSettings"), (_, _) => OpenSoundSettings());
        settings.HorizontalAlignment = HorizontalAlignment.Left;
        settings.Margin = new Thickness(8, 6, 0, 4);
        column.Children.Add(settings);
        return column;
    }

    private void OpenSoundSettings()
    {
        Close(animated: true);
        Ui.Open("ms-settings:sound");
    }

    private void ChooseOutput(AudioOutput output)
    {
        _outputMessage = null;
        if (!output.IsDefault && AudioOutputs.SetDefault(output.Id) is { } failure)
        {
            AppLog.Write("Audio output switch failed: " + failure);
            _outputMessage = UiText.Get("ControlOutputFailed"); // without the device's name: a long one breaks up across lines in Arabic
        }
        Rebuild();
    }

    /// <summary>A row of the output picker: a speaker or headphones icon, the device's full name and what stands at its end.</summary>
    private static FrameworkElement OutputRow(string name, bool headphones, FrameworkElement? end, string spoken, Action click, bool current = false)
    {
        var icon = Ui.Icon(headphones ? "IconHeadphones" : "IconVolume", 14, brushKey: "TextSecondary");
        icon.Margin = new Thickness(0, 0, 10, 0);
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        if (end is not null)
        {
            DockPanel.SetDock(end, Dock.Right);
            row.Children.Add(end);
        }
        row.Children.Add(OwnDirection(Ui.Text(name, 12, current ? FontWeights.SemiBold : FontWeights.Normal)));
        var item = new Border { Child = row, MinHeight = 32, Padding = new Thickness(8, 3, 8, 3), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, ToolTip = name };
        item.MouseEnter += (_, _) => item.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
        item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
        if (current) System.Windows.Automation.AutomationProperties.SetItemStatus(item, UiText.Get("ControlOutputCurrent"));
        Clickable(item, spoken, click);
        return item;
    }

    private FrameworkElement BrightnessCard(int level)
    {
        var icon = Centered(Ui.Icon("IconSun", 16));
        icon.Width = icon.Height = 30;
        var slider = new BrightnessSlider { Value = level, VerticalAlignment = VerticalAlignment.Center, Height = 22 };
        slider.ValueChanged += (_, e) =>
        {
            // Applied every 120 ms while dragging (not only once the drag stops), newest value last.
            _pendingBrightness = (int)Math.Round(e.NewValue);
            if (!_brightnessDelay.IsEnabled) _brightnessDelay.Start();
        };
        return SliderCard(UiText.Get("CcBrightness"), icon, slider);
    }

    private FrameworkElement SliderCard(string title, FrameworkElement icon, Slider slider, FrameworkElement? below = null)
    {
        System.Windows.Automation.AutomationProperties.SetName(slider, title);
        var row = new DockPanel();
        icon.Margin = new Thickness(-4, 0, 6, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(slider);
        var column = new StackPanel();
        var header = Ui.Text(title, 12.5, FontWeights.SemiBold);
        header.Margin = new Thickness(0, 0, 0, 4);
        column.Children.Add(header);
        column.Children.Add(row);
        if (below is not null) column.Children.Add(below);
        return Glass(column, new Thickness(16, 10, 16, 8), 16);
    }

    private static Slider Slider(double value, bool enabled, Action<double> changed)
    {
        var slider = new Slider { Value = value, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center, Height = 22 };
        slider.SetResourceReference(StyleProperty, "WidgetSlider");
        slider.ValueChanged += (_, e) => changed(e.NewValue);
        return slider;
    }

    // ---- Battery and shortcuts -------------------------------------------------------------

    private FrameworkElement BatteryCard(BatteryStatus.State battery)
    {
        var status = battery.Charging ? UiText.Get("CcCharging")
            : battery.OnAc ? UiText.Get("CcPlugged")
            : battery.Remaining is { } left ? UiText.Format("CcOnBattery", UiText.Format("HoursMinutes", (int)left.TotalHours, left.Minutes))
            : UiText.Get("CcBattery");
        var percent = Ui.Text(UiText.Percent(battery.Percent), 20, FontWeights.SemiBold);
        percent.VerticalAlignment = VerticalAlignment.Center;
        percent.Margin = new Thickness(0, 0, 14, 0);
        var fill = battery.Percent <= 20 && !battery.OnAc ? Ui.Solid("#FFFF453A") : battery.Charging ? Ui.Solid("#FF30D158") : On;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(UiText.Get("CcBattery"), 12.5, FontWeights.SemiBold));
        text.Children.Add(Ui.Text(status, 11, brushKey: "TextSecondary"));
        var bar = Ui.Bar(battery.Percent, 70, 8, fill);
        bar.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        DockPanel.SetDock(percent, Dock.Left);
        DockPanel.SetDock(bar, Dock.Right);
        row.Children.Add(percent);
        row.Children.Add(bar);
        row.Children.Add(text);
        return Glass(row, new Thickness(16, 10, 16, 10), 16);
    }

    /// <summary>Keep the PC awake: shows the state and opens the durations. Uses the same menu as the dock menu.</summary>
    private FrameworkElement KeepAwakeCard()
    {
        var active = KeepAwake.Active;
        var title = Ui.Text(UiText.Get("KeepAwake"), 12.5, FontWeights.SemiBold);
        var status = Ui.Text(KeepAwake.StatusText(), 11, brushKey: "TextSecondary");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(title);
        text.Children.Add(status);
        var circle = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = active ? On : Off, Child = Centered(Ui.Icon("IconCoffee", 15, Ui.White, null)), Margin = new Thickness(0, 0, 9, 0) };
        var row = new DockPanel();
        DockPanel.SetDock(circle, Dock.Left);
        row.Children.Add(circle);
        row.Children.Add(text);
        var card = Glass(row, new Thickness(10), 16);
        Clickable(card, UiText.Get("KeepAwake") + ", " + KeepAwake.StatusText(), () =>
        {
            var menu = new ContextMenu { PlacementTarget = card, Placement = PlacementMode.Bottom };
            KeepAwake.FillMenu(menu.Items, message => { Ui.ShowHud("IconCoffee", message); Dispatcher.BeginInvoke(Refresh); });
            OpenMenu(menu);
        });
        return card;
    }

    private FrameworkElement Shortcuts()
    {
        var row = new UniformGrid { Columns = 3 };
        row.Children.Add(Shortcut("IconCamera", UiText.Get("CcScreenshot"), () => Ui.Open("ms-screenclip:")));
        row.Children.Add(Shortcut("IconLock", UiText.Get("CcLock"), () => LockWorkStation()));
        var windowsSettings = Shortcut("IconSettings", UiText.Get("CcWindowsSettings"), () => Ui.Open("ms-settings:"));
        windowsSettings.ToolTip = UiText.Get("CcWindowsSettingsTip");
        row.Children.Add(windowsSettings);
        row.Children.Add(Shortcut("IconDock", UiText.Get("CcDockSettings"), () => OpenAppSettings()));
        row.Children.Add(Shortcut("IconCast", UiText.Get("CcCast"), () => ToolsWidget.SendWinKey(0x4B)));
        FrameworkElement? project = null;
        project = Shortcut("IconMonitor", UiText.Get("CcProject"), () => OpenDisplayModes(project!), closes: false);
        row.Children.Add(project);
        return Glass(row, new Thickness(6, 10, 6, 8), 16);
    }

    private FrameworkElement Shortcut(string iconKey, string label, Action run, bool closes = true)
    {
        var circle = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18), Child = Centered(Ui.Icon(iconKey, 15)), HorizontalAlignment = HorizontalAlignment.Center };
        circle.SetResourceReference(Border.BackgroundProperty, "SurfaceHover");
        var text = Ui.Text(label, 10.5, brushKey: "TextSecondary");
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Margin = new Thickness(0, 5, 0, 0);
        var column = new StackPanel();
        column.Children.Add(circle);
        column.Children.Add(text);
        var button = new Button { Content = column, ToolTip = label, Padding = new Thickness(1, 3, 1, 4) };
        button.SetResourceReference(StyleProperty, "WidgetLinkButton");
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) =>
        {
            if (closes) Close(animated: true);
            run();
        };
        return button;
    }

    private static FrameworkElement Centered(FrameworkElement child)
    {
        child.HorizontalAlignment = HorizontalAlignment.Center;
        child.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid();
        grid.Children.Add(child);
        return grid;
    }

    [DllImport("user32.dll")] private static extern bool LockWorkStation();
}

/// <summary>
/// Built-in display brightness through WMI (laptops and tablets; external monitors are not covered).
/// WMI is called on a worker thread so the panel never waits for it.
/// </summary>
internal static class Brightness
{
    private static bool _unsupported;

    /// <summary>The last level read, or null when there is no adjustable display.</summary>
    public static int? Current { get; private set; }

    /// <summary>Whether it has been read at least once (until then <see cref="Current"/> says nothing).</summary>
    public static bool Known { get; private set; }

    public static Task RefreshAsync() => _unsupported ? Task.CompletedTask : Task.Run(() =>
    {
        try
        {
            foreach (dynamic item in Query("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
            {
                Current = Convert.ToInt32(item.Properties_.Item("CurrentBrightness").Value);
                Known = true;
                return;
            }
            _unsupported = true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FormatException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            System.Diagnostics.Trace.TraceWarning("Brightness unavailable: {0}", ex.Message);
        }
        Current = null;
        Known = true;
    });

    private static readonly object Gate = new();
    private static int _wanted = -1;

    /// <summary>
    /// Sets the level. Calls run one at a time and only the newest level is applied, so a fast
    /// drag never ends on an older value that finished last.
    /// </summary>
    public static Task SetAsync(int level)
    {
        Interlocked.Exchange(ref _wanted, Math.Clamp(level, 0, 100));
        return Task.Run(() =>
        {
            lock (Gate)
            {
                var target = Interlocked.Exchange(ref _wanted, -1);
                if (target < 0) return; // a newer call already applied it
                try
                {
                    // Through ExecMethod_ with fresh parameters: calling WmiSetBrightness directly on
                    // the object works once and then fails with "unspecified error" (stuck dimmed).
                    foreach (dynamic item in Query("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
                    {
                        dynamic parameters = item.Methods_.Item("WmiSetBrightness").InParameters.SpawnInstance_();
                        parameters.Properties_.Item("Timeout").Value = 1;
                        parameters.Properties_.Item("Brightness").Value = (byte)target;
                        item.ExecMethod_("WmiSetBrightness", parameters);
                    }
                    Current = target;
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                {
                    System.Diagnostics.Trace.TraceWarning("Could not set brightness: {0}", ex.Message);
                }
            }
        });
    }

    private static dynamic Query(string wql)
    {
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator") ?? throw new COMException("WMI is not available.");
        dynamic locator = Activator.CreateInstance(type)!;
        dynamic service = locator.ConnectServer(".", @"root\wmi");
        service.Security_.ImpersonationLevel = 3; // impersonate
        return service.ExecQuery(wql);
    }
}
