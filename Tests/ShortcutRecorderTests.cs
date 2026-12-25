using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Provider;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The record-a-shortcut row: what it saves, what it says before saving, and what a screen reader reads. Keys are fed in; nothing is typed.</summary>
[Collection("UiText")]
public class ShortcutRecorderTests
{
    private const uint Alt = 1, Ctrl = 2, Shift = 4;
    private const int Esc = 0x1B, LeftCtrl = 0xA2;

    private sealed class Page
    {
        internal DockSettings Settings = new();
        internal readonly HashSet<string> Elsewhere = [];
        internal readonly Dictionary<int, KeyChord> Held = [];
        internal ShortcutHost Host = null!;

        internal ShortcutRecorderBox Row(string id)
        {
            Host = new(() => Settings, () => true,
                (number, chord) => !Elsewhere.Contains(chord.ToString()) && Held.TryAdd(number, chord), number => Held.Remove(number), (_, _) => { });
            return new ShortcutRecorderBox(id, () => Settings, change => { Settings = change(Settings); Host.Sync(); }, () => Host);
        }

        internal string Keys(string id) => ShortcutActions.ChordOf(Settings, ShortcutActions.ById(id)!)?.ToString() ?? "";
    }

    [Fact]
    public void SafeKeysAreSavedAtOnceAndDockhavensOwnPauseMeanwhile() => Sta.Run(() =>
    {
        var page = new Page();
        var row = page.Row("lock");
        row.Begin();
        Assert.Empty(page.Held);
        row.Press(Ctrl, LeftCtrl); // a modifier alone is not the end of a shortcut
        Assert.True(row.Recording);
        row.Press(Ctrl | Alt, 0x78 /* F9 */);
        Assert.False(row.Recording);
        Assert.Equal("Ctrl+Alt+F9", page.Keys("lock"));
        Assert.Contains(page.Held.Values, chord => chord.ToString() == "Ctrl+Alt+F9");
    });

    [Theory]
    [InlineData(Alt | Shift, 'Q', "another action has them")]
    [InlineData(Ctrl | Alt, 'E', "AltGr types with them")]
    [InlineData(Ctrl | Alt, 0x7A /* F11 */, "another app has them")]
    public void AConflictIsShownAndNothingIsSavedUntilSaveIsPressed(uint modifiers, int key, string why) => Sta.Run(() =>
    {
        var page = new Page();
        page.Elsewhere.Add("Ctrl+Alt+F11");
        var row = page.Row("lock");
        row.Begin();
        row.Press(modifiers, key);
        Assert.True(row.Pending is not null, why);
        Assert.Equal(Visibility.Visible, row.SaveButton.Visibility);
        Assert.NotEmpty(row.Message.Text);
        Assert.Equal("", page.Keys("lock"));
        Assert.NotEmpty(page.Held); // our own shortcuts are back while the question is open

        row.SaveButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(new KeyChord(modifiers, key).ToString(), page.Keys("lock"));
        Assert.Equal(Visibility.Collapsed, row.SaveButton.Visibility);
    });

    [Fact]
    public void CancelAndEscKeepTheOldKeys() => Sta.Run(() =>
    {
        var page = new Page();
        var row = page.Row("quicksearch");
        row.Begin();
        row.Press(0, Esc);
        Assert.False(row.Recording);
        row.Begin();
        row.Press(Ctrl | Alt, 'E');
        row.CancelButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Null(row.Pending);
        Assert.Equal("Alt+Shift+Space", page.Keys("quicksearch"));
        Assert.Contains(page.Held.Values, chord => chord.ToString() == "Alt+Shift+Space");
    });

    /// <summary>The window hears a key before the control that has the focus does: its own Esc must leave a recording alone.</summary>
    [Fact]
    public void EscWhileRecordingGivesUpTheRecordingAndNotTheWindow() => Sta.Run(() =>
    {
        var page = new Page();
        var row = page.Row("lock");
        var window = new Window { Content = row, ShowActivated = false, ShowInTaskbar = false };
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.PreviewKeyDown += (_, e) => SettingsWindow.CloseOnEsc(window, e);
        void PressEsc() => row.RecordButton.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            new NoScreen(), 0, System.Windows.Input.Key.Escape) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });

        row.Begin();
        PressEsc();
        Assert.False(closed);
        Assert.False(row.Recording);
        row.Begin();
        row.Press(Shift, Esc); // Shift+Esc is no shortcut: the recorder says so and keeps listening
        Assert.True(row.Recording);
        PressEsc();
        Assert.False(closed);
        PressEsc(); // nothing is being recorded now
        Assert.True(closed);
    });

    private sealed class NoScreen : PresentationSource
    {
        public override System.Windows.Media.Visual RootVisual { get; set; } = null!;
        public override bool IsDisposed => false;
        protected override System.Windows.Media.CompositionTarget GetCompositionTargetCore() => null!;
    }

    /// <summary>A switched-off row shows its built-in keys; recording exactly those still switches it on.</summary>
    [Theory]
    [InlineData("screentext", 'T')]
    [InlineData("colorpicker", 'C')]
    [InlineData("quiet", 'Q')]
    [InlineData("standby", 'S')]
    public void RecordingTheShownKeysOfASwitchedOffRowSwitchesItOn(string id, char key) => Sta.Run(() =>
    {
        var page = new Page();
        var row = page.Row(id);
        Assert.False(row.SwitchBox!.IsChecked);
        row.Begin();
        row.Press(Alt | Shift, key);
        Assert.False(row.Recording);
        Assert.True(row.SwitchBox.IsChecked);
        Assert.Contains(page.Held.Values, chord => chord == new KeyChord(Alt | Shift, key));
    });

    [Fact]
    public void ClosingTheWindowWhileRecordingBringsTheShortcutsBack() => Sta.Run(() =>
    {
        var page = new Page();
        var row = page.Row("lock");
        var window = new Window { Content = row, ShowActivated = false, ShowInTaskbar = false };
        row.Begin();
        Assert.Empty(page.Held);
        window.Close();
        Assert.False(row.Recording);
        Assert.NotEmpty(page.Held);
    });

    [Fact]
    public void KeysThatCannotBeTakenAreRefusedAndTheRecorderKeepsListening() => Sta.Run(() =>
    {
        var page = new Page();
        var row = page.Row("lock");
        row.Begin();
        row.Press(Ctrl, 'C');
        Assert.True(row.Recording);
        Assert.Equal(UiText.Get("HotkeysEssential"), row.Message.Text);
        Assert.Null(row.Pending);
        Assert.Equal("", page.Keys("lock"));
    });

    [Fact]
    public void ARowSaysWhenItsKeysDoNotWork() => Sta.Run(() =>
    {
        var page = new Page();
        page.Elsewhere.Add("Alt+Shift+Space");
        var row = page.Row("quicksearch");
        Assert.Equal(UiText.Format("HotkeysNotRegistered", new KeyChord(Alt | Shift, 0x20).Display), row.Message.Text);
        Assert.Equal(row.Message.Text, AutomationProperties.GetHelpText(row.RecordButton));

        page.Settings = ShortcutActions.Assign(page.Settings, "lock", new KeyChord(Ctrl | Alt, 0x28 /* Down */));
        var taken = page.Row("launcher");
        Assert.Equal(UiText.Format("HotkeysTakenBy", ShortcutActions.ById("lock")!.Title()), taken.Message.Text);
    });

    /// <summary>A row whose keys another action took can take them back by recording them again.</summary>
    [Fact]
    public void RecordingTheSameKeysAgainTakesThemBack() => Sta.Run(() =>
    {
        var page = new Page();
        page.Settings = ShortcutActions.Assign(page.Settings, "lock", new KeyChord(Alt | Shift, 0x20 /* Space */));
        var row = page.Row("quicksearch");
        row.Begin();
        row.Press(Alt | Shift, 0x20);
        row.SaveButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal("", page.Keys("lock"));
        Assert.Equal("Alt+Shift+Space", page.Keys("quicksearch"));
    });

    [Fact]
    public void ResetBringsBackTheBuiltInKeys() => Sta.Run(() =>
    {
        var page = new Page();
        var row = page.Row("quicksearch");
        Assert.False(row.ResetButton.IsEnabled);
        row.Begin();
        row.Press(Ctrl | Alt, 0x78);
        Assert.True(row.ResetButton.IsEnabled);
        row.ResetButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal("Alt+Shift+Space", page.Keys("quicksearch"));
    });

    /// <summary>Narrator reads the row: each control says which action it belongs to, so two rows never sound alike.</summary>
    [Fact]
    public void EveryControlIsNamedAfterItsRow() => Sta.Run(() =>
    {
        var page = new Page();
        var rows = ShortcutActions.All.Select(action => page.Row(action.Id)).ToList();
        var names = rows.SelectMany(row => new FrameworkElement?[] { row.RecordButton, row.ResetButton, row.SwitchBox, row.SaveButton, row.CancelButton })
            .OfType<FrameworkElement>().Select(AutomationProperties.GetName).ToList();
        Assert.All(names, name => Assert.NotEmpty(name));
        Assert.Equal(names.Count, names.Distinct().Count());
    });

    [Fact]
    public void TheSwitchOfARowSwitches() => Sta.Run(() =>
    {
        var page = new Page();
        var row = page.Row("quiet");
        Assert.False(row.SwitchBox!.IsChecked);
        row.SwitchBox.IsChecked = true;
        Assert.True(page.Settings.QuietHotkey);
        Assert.Contains(page.Held.Values, chord => chord.ToString() == "Alt+Shift+Q");
    });

    /// <summary>Narrator flips a switch through UI Automation, which checks it without a click.</summary>
    [Fact]
    public void AScreenReaderCanFlipTheSwitchToo() => Sta.Run(() =>
    {
        var page = new Page();
        var row = page.Row("quiet");
        var peer = (IToggleProvider)new System.Windows.Automation.Peers.CheckBoxAutomationPeer(row.SwitchBox!);
        peer.Toggle();
        Assert.True(page.Settings.QuietHotkey);
        peer.Toggle();
        Assert.False(page.Settings.QuietHotkey);
    });
}
