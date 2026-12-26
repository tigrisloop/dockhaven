using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>PowerToys FancyZones and the hotkeys of the window commands: what it uses is left to it, and Settings says so.</summary>
[Collection("UiText")]
public class FancyZonesTests
{
    private const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;
    private const int Left = 0x25, Up = 0x26, PageUp = 0x21, PageDown = 0x22, Grave = 0xC0, NumPad1 = 0x61;

    /// <summary>FancyZones' settings.json as it writes it, cut to what matters here.</summary>
    private static string File(bool arrows = false, bool layouts = true, bool switching = true, bool rotation = false, int editorKey = Grave) => $$"""
        { "properties": {
            "fancyzones_overrideSnapHotkeys": { "value": {{(arrows ? "true" : "false")}} },
            "fancyzones_quickLayoutSwitch": { "value": {{(layouts ? "true" : "false")}} },
            "fancyzones_windowSwitching": { "value": {{(switching ? "true" : "false")}} },
            "fancyzones_monitorRotation": { "value": {{(rotation ? "true" : "false")}} },
            "fancyzones_editor_hotkey": { "value": { "win": true, "ctrl": false, "alt": false, "shift": true, "code": {{editorKey}}, "key": "" } },
            "fancyzones_nextTab_hotkey": { "value": { "win": true, "ctrl": false, "alt": false, "shift": false, "code": 34, "key": "" } }
          }, "name": "FancyZones", "version": "1.0" }
        """;

    private static bool Uses(string? settings, uint modifiers, int key) => FancyZones.Uses(settings, new KeyChord(modifiers, key));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{ "properties": [] }""")]
    [InlineData("""{ "properties": { "fancyzones_editor_hotkey": { "value": "Q" }, "fancyzones_windowSwitching": 5 } }""")]
    public void WithoutAReadableFileItsOwnDefaultsCount(string? settings)
    {
        Assert.True(Uses(settings, Win | Shift, Grave));      // the zone editor
        Assert.True(Uses(settings, Win, PageDown));           // the next window of a zone
        Assert.True(Uses(settings, Win, PageUp));
        Assert.True(Uses(settings, Win | Ctrl | Alt, '1'));   // a saved layout
        Assert.True(Uses(settings, Win | Ctrl | Alt, NumPad1));
        Assert.False(Uses(settings, Win, Left));              // the arrows are off until switched on
        Assert.False(Uses(settings, Alt, 'X'));               // and so is monitor rotation
        Assert.False(Uses(settings, Ctrl | Alt, 0x78));
    }

    [Fact]
    public void TheArrowsAreItsOwnOnlyWhileItOverridesSnapping()
    {
        Assert.True(Uses(File(arrows: true), Win, Left));
        Assert.True(Uses(File(arrows: true), Win | Alt, Up));
        Assert.True(Uses(File(arrows: true), Win | Ctrl | Alt, Left));
        Assert.False(Uses(File(arrows: true), Win | Shift, Left));
        Assert.False(Uses(File(arrows: true), Win | Ctrl, Left));
        Assert.False(Uses(File(arrows: true), Ctrl | Alt, Left));
        Assert.False(Uses(File(arrows: false), Win, Left));
    }

    [Fact]
    public void WhatItsSettingsSwitchOffOrChangeCounts()
    {
        Assert.False(Uses(File(layouts: false), Win | Ctrl | Alt, '1'));
        Assert.False(Uses(File(switching: false), Win, PageDown));
        Assert.True(Uses(File(rotation: true), Alt, 'X'));
        Assert.True(Uses(File(editorKey: 'Q'), Win | Shift, 'Q'));
        Assert.False(Uses(File(editorKey: 'Q'), Win | Shift, Grave));
    }

    // ---- The hotkeys of the window commands ----

    private static DockSettings Keys(params (string Id, string Chord)[] keys) =>
        new() { Hotkeys = new HotkeysSettings { Keys = keys.ToDictionary(k => k.Id, k => k.Chord) } };

    private sealed class Page
    {
        internal DockSettings Settings = new();
        internal bool Running = true;
        internal readonly Dictionary<int, KeyChord> Held = [];
        internal readonly List<KeyChord> Asked = [];
        internal readonly ShortcutHost Host;

        internal Page(DockSettings settings)
        {
            Settings = settings;
            Host = new(() => Settings, () => true, (id, chord) => Held.TryAdd(id, chord), id => Held.Remove(id), (_, _) => { },
                chord => { Asked.Add(chord); return Running && FancyZones.Uses(null, chord); });
        }

        internal bool Registered(string chord) => Held.Values.Any(held => held.ToString() == chord);
    }

    [Fact]
    public void EveryWindowCommandHasARowWithoutKeys()
    {
        Assert.All(WindowCommands.All, command =>
        {
            var row = ShortcutActions.ById(command.ShortcutId);
            Assert.NotNull(row);
            Assert.Null(row.Default);
        });
    }

    [Fact]
    public void KeysFancyZonesUsesAreNotTakenWhileItRuns()
    {
        var page = new Page(Keys(("windowLeftHalf", "Win+PageDown"), ("windowRightHalf", "Ctrl+Alt+F9")));
        using var host = page.Host;
        Assert.False(page.Registered("Win+PageDown"));
        Assert.True(page.Registered("Ctrl+Alt+F9"));
        Assert.Equal(["windowLeftHalf"], host.LeftToFancyZones);
        Assert.Empty(host.Failed);

        page.Running = false;
        host.Sync();
        Assert.True(page.Registered("Win+PageDown"));
        Assert.Empty(host.LeftToFancyZones);
    }

    /// <summary>Only the window commands step aside, and nothing is asked about FancyZones until one of them has keys.</summary>
    [Fact]
    public void WithoutKeysForAWindowCommandFancyZonesIsNotLookedFor()
    {
        var page = new Page(Keys(("lock", "Win+PageDown")));
        using var host = page.Host;
        Assert.Empty(page.Asked);
        Assert.True(page.Registered("Win+PageDown"));
    }

    [Fact]
    public void TheKeyboardRowSaysThatTheKeysAreLeftToFancyZones() => Sta.Run(() =>
    {
        var page = new Page(Keys(("windowLeftHalf", "Win+PageDown")));
        using var host = page.Host;
        var row = new ShortcutRecorderBox("windowLeftHalf", () => page.Settings, _ => { }, () => host);
        Assert.Equal(UiText.Format("WindowCommands_FancyZonesKeys", new KeyChord(Win, PageDown).Display), row.Message.Text);
    });
}
