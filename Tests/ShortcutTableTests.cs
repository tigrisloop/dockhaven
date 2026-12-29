using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class ShortcutTableTests
{
    private static KeyChord Chord(string text) => KeyChord.TryParse(text, out var chord) ? chord : throw new Xunit.Sdk.XunitException("not a shortcut: " + text);

    private static DockSettings Own(params (string Id, string Keys)[] keys) =>
        new() { Hotkeys = new HotkeysSettings { Keys = keys.ToDictionary(k => k.Id, k => k.Keys) } };

    private static ShortcutBinding Of(DockSettings settings, string id, bool fullDock = true) =>
        ShortcutActions.Resolve(settings, fullDock).Single(b => b.Action.Id == id);

    private static (string, uint, int)[] Active(DockSettings settings, bool fullDock = true) =>
        ShortcutActions.Resolve(settings, fullDock).Where(b => b.Active).Select(b => (b.Action.Id, b.Chord!.Value.Modifiers, b.Chord.Value.Key)).ToArray();

    /// <summary>The numbers 1.2.0 passed to RegisterHotKey (1 Alt, 2 Ctrl, 4 Shift). A person who never opens the new page keeps exactly these.</summary>
    private static readonly (string, uint, int)[] Version120 =
    [
        ("quicksearch", 5, 0x20), ("overview", 3, 0x26), ("launcher", 3, 0x28), ("notifications", 3, 0x25), ("controlcenter", 3, 0x27), ("dockkeys", 5, 0x44),
        ("profile1", 7, 0x31), ("profile2", 7, 0x32), ("profile3", 7, 0x33), ("profile4", 7, 0x34), ("profile5", 7, 0x35),
        ("profile6", 7, 0x36), ("profile7", 7, 0x37), ("profile8", 7, 0x38), ("profile9", 7, 0x39)
    ];

    [Fact]
    public void WithoutOwnShortcutsTheKeysAreThoseOfVersion120() => Assert.Equal(Version120.Order(), Active(new DockSettings()).Order());

    [Fact]
    public void TheFourSwitchesStillTurnTheirKeysOn()
    {
        var settings = new DockSettings { ScreenTextHotkey = true, ColorPickerHotkey = true, QuietHotkey = true, StandbyHotkey = true };
        (string, uint, int)[] four = [("screentext", 5, 0x54), ("colorpicker", 5, 0x43), ("quiet", 5, 0x51), ("standby", 5, 0x53)];
        Assert.Equal(Version120.Concat(four).Order(), Active(settings).Order());
    }

    [Fact]
    public void TheCompactDockHasEveryShortcutThatNeedsNoFullDock() =>
        Assert.Equal(Version120.Where(k => k.Item1 != "dockkeys" && !k.Item1.StartsWith("profile")).Order(), Active(new DockSettings(), fullDock: false).Order());

    [Fact]
    public void EveryRowOfTheTicketIsThere()
    {
        string[] ids = ["quicksearch", "overview", "launcher", "notifications", "controlcenter", "dockkeys", "screentext", "capturearea", "capturewindow", "capturescreen", "capturescrolling", "colorpicker", "quiet", "standby",
            "pip", "pipclick", "shelves", "showdesktop", "desktops", "quicknote", "lock", "start", "alttab", "shortcutsheet", "mars", "marscopy", "marsreplace", "marsfollowup", "marstranslate", "marsread",
            .. Enumerable.Range(1, 9).Select(i => "profile" + i),
            .. new[] { "LeftHalf", "RightHalf", "FirstThird", "MiddleThird", "LastThird", "Centre", "AlmostMaximize", "NextDisplay", "Restore",
                "MaximizeAll", "MinimizeOthers" }.Select(command => "window" + command),
            .. new[] { "pause", "focusLeft", "focusRight", "focusUp", "focusDown", "swapLeft", "swapRight", "swapUp", "swapDown",
                "resizeLeft", "resizeRight", "resizeUp", "resizeDown", "float", "retile" }.Select(command => "tiling" + command)];
        Assert.Equal(ids.Order(), ShortcutActions.All.Select(a => a.Id).Order());
    }

    /// <summary>The hot corners run the same table, by the ids they have always stored.</summary>
    [Fact]
    public void EveryHotCornerActionIsARow() =>
        Assert.All(HotCornerSettings.Actions.Where(a => a != "none"), id => Assert.NotNull(ShortcutActions.ById(id)));

    [Fact]
    public void AnOwnShortcutIsCheckedBeforeABuiltInOne()
    {
        var settings = Own(("lock", "Alt+Shift+Space"));
        Assert.True(Of(settings, "lock").Active);
        Assert.False(Of(settings, "quicksearch").Active);
        Assert.Equal("lock", Of(settings, "quicksearch").TakenBy);
    }

    [Fact]
    public void OfTwoEqualOwnShortcutsOneWorksAndTheOtherSaysWhoHasIt()
    {
        var settings = Own(("desktops", "Alt+Shift+K"), ("lock", "Alt+Shift+K"));
        Assert.True(Of(settings, "desktops").Active);
        Assert.Equal("desktops", Of(settings, "lock").TakenBy);
    }

    [Fact]
    public void WhatIsSwitchedOffOrMissingTakesNoKeys()
    {
        // Quiet mode's switch is off, and the compact dock has no dock keyboard: neither takes anything from a built-in shortcut.
        Assert.True(Of(Own(("quiet", "Alt+Shift+Space")), "quicksearch").Active);
        Assert.True(Of(Own(("dockkeys", "Alt+Shift+Space")), "quicksearch", fullDock: false).Active);
    }

    [Fact]
    public void ARecordedShortcutReplacesTheBuiltInOneAndResetBringsItBack()
    {
        var assigned = ShortcutActions.Assign(new DockSettings(), "quicksearch", Chord("Ctrl+Alt+F9"));
        Assert.Equal("Ctrl+Alt+F9", Of(assigned, "quicksearch").Chord.ToString());
        Assert.True(Of(assigned, "quicksearch").Custom);

        var reset = ShortcutActions.Reset(assigned, "quicksearch");
        Assert.Equal("Alt+Shift+Space", Of(reset, "quicksearch").Chord.ToString());
        Assert.False(Of(reset, "quicksearch").Custom);
    }

    [Fact]
    public void RecordingForASwitchedOffRowSwitchesItOn()
    {
        var assigned = ShortcutActions.Assign(new DockSettings(), "quiet", Chord("Ctrl+Alt+F9"));
        Assert.True(assigned.QuietHotkey);
        Assert.True(Of(assigned, "quiet").Active);
    }

    [Fact]
    public void TheNewestRecordingWinsOverAnotherOwnShortcut()
    {
        var first = ShortcutActions.Assign(new DockSettings(), "desktops", Chord("Alt+Shift+K"));
        var second = ShortcutActions.Assign(first, "lock", Chord("Alt+Shift+K"));
        Assert.True(Of(second, "lock").Active);
        Assert.Null(Of(second, "desktops").Chord);
    }

    /// <summary>Recording a built-in shortcut again must still take it away from whoever recorded it for themselves.</summary>
    [Fact]
    public void RecordingTheBuiltInKeysAgainIsTheBuiltInShortcut()
    {
        var moved = ShortcutActions.Assign(new DockSettings(), "lock", Chord("Alt+Shift+Space"));
        var back = ShortcutActions.Assign(moved, "quicksearch", Chord("Alt+Shift+Space"));
        Assert.True(Of(back, "quicksearch").Active);
        Assert.False(Of(back, "quicksearch").Custom);
        Assert.Null(Of(back, "lock").Chord);
    }

    [Fact]
    public void TheOtherActionsOnTheSameKeysAreNamedBeforeSaving()
    {
        // The built-in one counts even when its switch is off: turning it on later would not work.
        Assert.Equal(["quiet"], ShortcutActions.Users(new DockSettings(), Chord("Alt+Shift+Q"), "lock").Select(a => a.Id));
        Assert.Equal(["controlcenter"], ShortcutActions.Users(new DockSettings(), Chord("Ctrl+Alt+Right"), "lock").Select(a => a.Id));
        Assert.Empty(ShortcutActions.Users(new DockSettings(), Chord("Ctrl+Alt+Right"), "controlcenter"));
        Assert.Empty(ShortcutActions.Users(new DockSettings(), Chord("Ctrl+Alt+F9"), "lock"));
    }

    [Fact]
    public void AFileCannotBringInKeysThatCannotBeRecorded()
    {
        var keys = new Dictionary<string, string> { ["lock"] = "Ctrl+C", ["desktops"] = "A", ["overview"] = "rubbish", ["nothing"] = "Alt+Shift+K",
            ["quiet"] = null!, ["standby"] = "", ["start"] = "Ctrl+Alt+F9" };
        var clean = new HotkeysSettings { Keys = keys }.Clean();
        Assert.Equal(["standby=", "start=Ctrl+Alt+F9"], clean.Keys!.Select(k => k.Key + "=" + k.Value).Order());
        Assert.Same(clean, clean.Clean());
        Assert.Null(new HotkeysSettings().Clean().Keys);
    }

    [Fact]
    public void OwnShortcutsLoadFromTheFileAndAreInTheBackup()
    {
        var source = Directory.CreateTempSubdirectory("dockhaven-keys-");
        var target = Directory.CreateTempSubdirectory("dockhaven-keys-");
        try
        {
            var path = Path.Combine(source.FullName, "feature-settings.json");
            // A 1.2.0 file has the switches and no shortcuts.
            File.WriteAllText(path, """{ "QuietHotkey": true }""");
            var store = new DockSettingsStore(path);
            var (old, error) = store.Load();
            Assert.Null(error);
            Assert.Null(old.Hotkeys);
            Assert.True(Of(old, "quiet").Active);

            Assert.Null(store.Save(ShortcutActions.Assign(old, "lock", Chord("Ctrl+Alt+F9"))));
            Assert.Equal("Ctrl+Alt+F9", Of(store.Load().Item1, "lock").Chord.ToString());

            var zip = Path.Combine(source.FullName, "backup.zip");
            SettingsBackup.Export(source.FullName, zip);
            SettingsBackup.Import(target.FullName, zip);
            var restored = new DockSettingsStore(Path.Combine(target.FullName, "feature-settings.json")).Load().Item1;
            Assert.Equal("Ctrl+Alt+F9", Of(restored, "lock").Chord.ToString());
        }
        finally
        {
            source.Delete(true);
            target.Delete(true);
        }
    }
}
