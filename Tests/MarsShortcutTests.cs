using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Mars' shortcuts are rows of the one table. Nothing is registered with Windows: a stand-in takes the keys.</summary>
public sealed class MarsShortcutTests
{
    private static readonly string[] BoxRows = ["marscopy", "marsreplace", "marsfollowup", "marstranslate", "marsread"];
    private static readonly DockSettings On = new() { Mars = new MarsSettings("ollama") };

    private sealed class Keys
    {
        internal DockSettings Settings = new();
        internal readonly Dictionary<int, KeyChord> Held = [];
        internal readonly HashSet<string> Elsewhere = [];
        internal readonly List<string> Told = [];

        internal ShortcutHost Host() => new(() => Settings, () => true,
            (id, chord) => !Elsewhere.Contains(chord.ToString()) && Held.TryAdd(id, chord), id => Held.Remove(id),
            (action, chord) => Told.Add(action.Id + " " + chord));

        internal IEnumerable<string> Registered => Held.Values.Select(c => c.ToString());
    }

    private static string? Active(DockSettings settings, string id, bool fullDock = true)
    {
        var row = ShortcutActions.Resolve(settings, fullDock).Single(b => b.Action.Id == id);
        return row.Active ? row.Chord!.Value.ToString() : null;
    }

    [Theory]
    [InlineData("mars", "Ctrl+Alt+Space")]
    [InlineData("marscopy", "Ctrl+Alt+C")]
    [InlineData("marsreplace", "Ctrl+Alt+V")]
    [InlineData("marsfollowup", "Ctrl+Alt+F")]
    [InlineData("marstranslate", "Ctrl+Alt+T")]
    [InlineData("marsread", "Ctrl+Alt+R")]
    public void TheKeysWorkOnlyWhileAProviderIsSetAlsoOnTheCompactDock(string id, string keys)
    {
        Assert.Null(Active(new DockSettings(), id));
        Assert.Null(Active(new DockSettings { Mars = new MarsSettings(Language: "Arabic") }, id));
        Assert.Equal(keys, Active(On, id));
        Assert.Equal(keys, Active(On, id, fullDock: false));
    }

    [Fact]
    public void SettingAProviderTakesTheMarsKeysAndNothingElseUntilTheBoxIsOpen()
    {
        var keys = new Keys();
        using var host = keys.Host();
        Assert.DoesNotContain("Ctrl+Alt+Space", keys.Registered);

        keys.Settings = On;
        host.Sync();

        Assert.Contains("Ctrl+Alt+Space", keys.Registered);
        Assert.DoesNotContain("Ctrl+Alt+C", keys.Registered);
        Assert.DoesNotContain("Ctrl+Alt+V", keys.Registered);
        Assert.DoesNotContain("Ctrl+Alt+F", keys.Registered);
        Assert.DoesNotContain("Ctrl+Alt+T", keys.Registered);
        Assert.DoesNotContain("Ctrl+Alt+R", keys.Registered);
    }

    [Fact]
    public void TheBoxKeysAreTakenWhileTheBoxIsOpenAndGoToIt()
    {
        var keys = new Keys { Settings = On };
        using var host = keys.Host();
        var pressed = new List<string>();
        Action<string> box = pressed.Add;

        host.OpenBox(box);
        Assert.Contains("Ctrl+Alt+C", keys.Registered);
        Assert.Contains("Ctrl+Alt+V", keys.Registered);
        Assert.Contains("Ctrl+Alt+F", keys.Registered);
        Assert.Contains("Ctrl+Alt+T", keys.Registered);
        Assert.Contains("Ctrl+Alt+R", keys.Registered);
        foreach (var id in BoxRows) host.BoxKey(id);
        Assert.Equal(BoxRows, pressed);

        host.CloseBox(box);
        Assert.DoesNotContain("Ctrl+Alt+C", keys.Registered);
        Assert.Contains("Ctrl+Alt+Space", keys.Registered);
        host.BoxKey("marscopy");
        Assert.Equal(5, pressed.Count);
    }


    /// <summary>A key of the box is only taken while the box is open: until then another shortcut with the same keys has them.</summary>
    [Fact]
    public void AKeyOfAClosedBoxTakesNothingAway()
    {
        var keys = new Keys { Settings = ShortcutActions.Assign(On, "marscopy", ShortcutActions.ById("mars")!.Default!.Value) };
        using var host = keys.Host();
        string Holder() => host.ActionOf(Assert.Single(keys.Held, pair => pair.Value.ToString() == "Ctrl+Alt+Space").Key)!.Id;
        Assert.Equal("mars", Holder());
        Assert.Equal("Ctrl+Alt+Space", Active(keys.Settings, "mars"));

        Action<string> box = _ => { };
        host.OpenBox(box);
        Assert.Equal("marscopy", Holder());

        host.CloseBox(box);
        Assert.Equal("mars", Holder());
        Assert.Empty(keys.Told);
    }
    [Fact]
    public void AnOlderBoxClosingDoesNotTakeTheKeysFromTheNewOne()
    {
        var keys = new Keys { Settings = On };
        using var host = keys.Host();
        Action<string> first = _ => { }, second = _ => { };

        host.OpenBox(first);
        host.OpenBox(second);
        host.CloseBox(first);

        Assert.Contains("Ctrl+Alt+C", keys.Registered);
    }

    [Fact]
    public void KeysThatAnotherAppHasAreSaid()
    {
        var keys = new Keys();
        keys.Elsewhere.Add("Ctrl+Alt+Space");
        using var host = keys.Host();

        keys.Settings = On;
        host.Sync();
        host.Sync();

        Assert.Equal(["mars Ctrl+Alt+Space"], keys.Told);
        Assert.Contains("mars", host.Failed);
    }

    [Fact]
    public void AnOwnShortcutReplacesTheBuiltInOne()
    {
        var settings = ShortcutActions.Assign(On, "marscopy", new KeyChord(KeyChord.Ctrl | KeyChord.Shift, 0x78 /* F9 */));

        Assert.Equal("Ctrl+Shift+F9", Active(settings, "marscopy"));
        Assert.Equal("Ctrl+Alt+C", Active(ShortcutActions.Reset(settings, "marscopy"), "marscopy"));
        Assert.Equal("Ctrl+Shift+F9", Active(settings with { Hotkeys = settings.Hotkeys!.Clean() }, "marscopy"));
    }
}
