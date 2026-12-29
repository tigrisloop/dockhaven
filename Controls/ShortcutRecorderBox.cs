using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// The record-a-shortcut row of one action in <see cref="ShortcutActions"/>: its name, its switch where it has one, the keys (a button
/// that records new ones) and Reset. Keys that could cause trouble are named before anything is saved. While it listens, Dockhaven's own
/// shortcuts are released, so that they reach the recorder.
/// </summary>
internal sealed class ShortcutRecorderBox : StackPanel
{
    private const int Escape = 0x1B;

    private readonly ShortcutAction _action;
    private readonly Func<DockSettings> _settings;
    private readonly Action<Func<DockSettings, DockSettings>> _save;
    private readonly Func<ShortcutHost?> _host;
    private Window? _window;
    private readonly StackPanel _question = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };

    internal Button RecordButton { get; } = new() { MinWidth = 150, Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Center };
    internal Button ResetButton { get; } = new() { Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Center };
    internal Button SaveButton { get; } = new() { Padding = new Thickness(12, 4, 12, 4), Visibility = Visibility.Collapsed };
    internal Button CancelButton { get; } = new() { Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4), Visibility = Visibility.Collapsed };
    internal CheckBox? SwitchBox { get; }
    internal TextBlock Message { get; } = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };

    internal bool Recording { get; private set; }

    /// <summary>Keys that were pressed and wait for Save or Cancel.</summary>
    internal KeyChord? Pending { get; private set; }

    /// <param name="save">Saves one change on top of what is saved then.</param>
    /// <param name="host">The running registration; null when nothing is registered (a test, or before start).</param>
    internal ShortcutRecorderBox(string actionId, Func<DockSettings> settings, Action<Func<DockSettings, DockSettings>> save, Func<ShortcutHost?> host)
    {
        _action = ShortcutActions.ById(actionId) ?? throw new ArgumentException("Unknown shortcut " + actionId, nameof(actionId));
        _settings = settings;
        _save = save;
        _host = host;
        var title = _action.Title();

        // A grid, not a dock panel: Tab and a screen reader take the children in the order they were added, which has to be the shown one.
        var line = new Grid();
        ResetButton.Content = UiText.Get("HotkeysReset");
        AutomationProperties.SetName(ResetButton, $"{title}: {UiText.Get("HotkeysReset")}");
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        name.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        if (_action.Switch is { } toggle)
        {
            var label = toggle.Label();
            SwitchBox = new CheckBox { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            SwitchBox.SetResourceReference(StyleProperty, "SettingsSwitch");
            // A switch of its own (Start, Alt+Tab) is not the shortcut: its name stands under the title. The others are named after the row.
            var spoken = $"{title}: {(toggle.Gates ? UiText.Get("HotkeysSwitchName") : label)}";
            AutomationProperties.SetName(SwitchBox, spoken);
            SwitchBox.ToolTip = spoken;
            // Not Click: a screen reader checks the box without one. Refresh sets it to what is saved, which is no change to save.
            RoutedEventHandler flipped = (_, _) =>
            {
                var on = SwitchBox.IsChecked == true;
                if (on == toggle.Get(_settings())) return;
                _save(s => toggle.Set(s, on));
                Refresh();
            };
            SwitchBox.Checked += flipped;
            SwitchBox.Unchecked += flipped;
            if (!toggle.Gates) name.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7 });
        }
        foreach (var part in new FrameworkElement?[] { name, SwitchBox, RecordButton, ResetButton })
        {
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = part == name ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            if (part is null) continue;
            Grid.SetColumn(part, line.ColumnDefinitions.Count - 1);
            line.Children.Add(part);
        }

        SaveButton.Content = UiText.Get("HotkeysSave");
        CancelButton.Content = UiText.Get("HotkeysCancel");
        AutomationProperties.SetName(SaveButton, $"{title}: {UiText.Get("HotkeysSave")}");
        AutomationProperties.SetName(CancelButton, $"{title}: {UiText.Get("HotkeysCancel")}");
        AutomationProperties.SetLiveSetting(Message, AutomationLiveSetting.Polite);
        _question.Children.Add(SaveButton);
        _question.Children.Add(CancelButton);
        RecordButton.FlowDirection = FlowDirection.LeftToRight; // keys read "Ctrl+Alt+↑" in every language
        RecordButton.Tag = this; // the window asks whose button has the focus before it takes Esc for itself
        Children.Add(line);
        Children.Add(Message);
        Children.Add(_question);

        RecordButton.Click += (_, _) => Begin();
        ResetButton.Click += (_, _) => { ClearQuestion(); _save(s => ShortcutActions.Reset(s, _action.Id)); Refresh(); };
        SaveButton.Click += (_, _) => { if (Pending is { } chord) Commit(chord); RecordButton.Focus(); };
        CancelButton.Click += (_, _) => { ClearQuestion(); Refresh(); RecordButton.Focus(); };
        // The focus moves to Save while the recorded keys are still down: a held Enter must not answer the question by itself.
        SaveButton.PreviewKeyDown += (_, e) => e.Handled = e.IsRepeat;
        RecordButton.PreviewKeyDown += (_, e) => KeyDownWhileRecording(e);
        RecordButton.PreviewKeyUp += (_, e) =>
        {
            if (!Recording) return;
            e.Handled = true; // a released Alt must not open a menu
            if (KeyOf(e) == Key.Snapshot) Press((uint)Modifiers(), KeyInterop.VirtualKeyFromKey(Key.Snapshot)); // Print Screen only sends this
        };
        RecordButton.LostKeyboardFocus += (_, _) => Stop();
        Refresh();
    }

    private static Key KeyOf(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key
    };

    /// <summary>WPF's modifier bits are the ones Windows' RegisterHotKey takes. The Windows keys are asked for separately: WPF leaves them out.</summary>
    private static ModifierKeys Modifiers() =>
        Keyboard.Modifiers | (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin) ? ModifierKeys.Windows : ModifierKeys.None);

    private void KeyDownWhileRecording(KeyEventArgs e)
    {
        if (!Recording) return;
        var key = KeyOf(e);
        var modifiers = Modifiers();
        // Tab keeps moving the focus, so the keyboard can always leave.
        if (key == Key.Tab && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            Stop();
            return;
        }
        e.Handled = true;
        if (!e.IsRepeat) Press((uint)modifiers, KeyInterop.VirtualKeyFromKey(key));
    }

    internal void Begin()
    {
        if (Recording) return;
        ClearQuestion();
        Recording = true;
        _host()?.Pause();
        RecordButton.Content = UiText.Get("HotkeysPress");
        AutomationProperties.SetName(RecordButton, $"{_action.Title()}: {UiText.Get("HotkeysPress")}");
        Say("");
        RecordButton.Focus();
        // The shortcuts must come back also when the window goes away or behind another: Unloaded is not sent for a closing window.
        _window = Window.GetWindow(this);
        if (_window is null) return;
        _window.Closed += WindowLeft;
        _window.Deactivated += WindowLeft;
    }

    private void WindowLeft(object? sender, EventArgs e) => Stop();

    /// <summary>One key with its modifiers, while recording. Esc alone gives up.</summary>
    internal void Press(uint modifiers, int key)
    {
        if (!Recording) return;
        if (modifiers == 0 && key == Escape)
        {
            Stop();
            return;
        }
        if (!KeyChord.IsKey(key)) return; // a modifier on its own: the rest is still to come
        var chord = new KeyChord(modifiers, key);
        if (chord.Refusal is { } why)
        {
            Say(UiText.Get(why));
            return;
        }
        var settings = _settings();
        var users = ShortcutActions.Users(settings, chord, _action.Id).ToList();
        // Nothing to change, unless the row is off: the keys it shows do nothing yet, and recording them switches it on.
        if (ShortcutActions.ChordOf(settings, _action) == chord && users.Count == 0 && (_action.Switch is not { Gates: true } gate || gate.Get(settings)))
        {
            Stop();
            return;
        }
        var warnings = users.Select(other => UiText.Format("HotkeysAlsoUsed", other.Title()))
            .Concat(chord.Warnings.Select(UiText.Get)).ToList();
        // Asked while Dockhaven's own keys are released, so a "no" is someone else.
        if (_host() is { } host && !host.IsFree(chord)) warnings.Add(UiText.Get("HotkeysInUse"));
        if (warnings.Count == 0)
        {
            Commit(chord);
            return;
        }
        Stop();
        Pending = chord;
        RecordButton.Content = chord.Display;
        SaveButton.Visibility = CancelButton.Visibility = Visibility.Visible;
        Say(string.Join(" ", warnings));
        SaveButton.Focus();
    }

    private void Commit(KeyChord chord)
    {
        Stop();
        ClearQuestion();
        _save(s => ShortcutActions.Assign(s, _action.Id, chord));
        Refresh();
    }

    private void Stop()
    {
        if (!Recording) return;
        Recording = false;
        if (_window is not null)
        {
            _window.Closed -= WindowLeft;
            _window.Deactivated -= WindowLeft;
            _window = null;
        }
        _host()?.Resume();
        Refresh();
    }

    private void ClearQuestion()
    {
        Pending = null;
        SaveButton.Visibility = CancelButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>Shows what is saved now. A recording or an open question is left alone.</summary>
    internal void Refresh()
    {
        var settings = _settings();
        if (SwitchBox is not null) SwitchBox.IsChecked = _action.Switch!.Get(settings);
        if (Recording || Pending is not null) return;
        var row = ShortcutActions.Resolve(settings, fullDock: true).First(b => b.Action == _action);
        var keys = row.Chord?.Display ?? UiText.Get("HotkeysNone");
        RecordButton.Content = keys;
        AutomationProperties.SetName(RecordButton, $"{_action.Title()}: {keys}");
        ResetButton.IsEnabled = row.Custom;
        Say(row.TakenBy is { } owner ? UiText.Format("HotkeysTakenBy", ShortcutActions.ById(owner)!.Title())
            : row.Chord is not null && _host()?.LeftToFancyZones.Contains(_action.Id) == true ? UiText.Format("WindowCommands_FancyZonesKeys", keys)
            : row.Chord is not null && _host()?.Failed.Contains(_action.Id) == true ? UiText.Format("HotkeysNotRegistered", keys)
            : "");
    }

    private void Say(string text)
    {
        var changed = Message.Text != text;
        Message.Text = text;
        Message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetHelpText(RecordButton, text);
        if (changed && text.Length > 0) UIElementAutomationPeer.CreatePeerForElement(Message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
