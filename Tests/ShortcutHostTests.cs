using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

[Collection("UiText")]
public class ShortcutHostTests
{
    /// <summary>Stands in for RegisterHotKey: like Windows, it refuses keys that are already taken.</summary>
    private sealed class FakeKeys
    {
        internal readonly Dictionary<int, KeyChord> Held = [];
        internal readonly HashSet<KeyChord> Elsewhere = [];

        internal bool Register(int id, KeyChord chord)
        {
            if (Elsewhere.Contains(chord) || Held.ContainsValue(chord) || Held.ContainsKey(id)) return false;
            Held[id] = chord;
            return true;
        }

        internal void Unregister(int id) => Held.Remove(id);
    }

    private static KeyChord Chord(string text) => KeyChord.TryParse(text, out var chord) ? chord : throw new Xunit.Sdk.XunitException("not a shortcut: " + text);

    /// <summary>The settings the host reads; as the app does, a save is followed by <see cref="ShortcutHost.Sync"/>.</summary>
    private sealed class Settings
    {
        internal DockSettings Current = new();
        internal ShortcutHost? Host;

        internal void Save(DockSettings settings)
        {
            Current = settings;
            Host?.Sync();
        }
    }

    private static void With(Action<Settings, FakeKeys> test) => test(new Settings(), new FakeKeys());

    private static ShortcutHost Host(Settings preferences, FakeKeys keys, bool fullDock = true, List<string>? told = null) =>
        preferences.Host = new(() => preferences.Current, () => fullDock, keys.Register, keys.Unregister, (action, _) => told?.Add(action.Id));

    [Fact]
    public void TheKeysOfTheTableAreRegisteredAndFollowTheSettings() => With((preferences, keys) =>
    {
        using var host = Host(preferences, keys);
        Assert.Equal(15, keys.Held.Count);
        Assert.Contains(Chord("Alt+Shift+Space"), keys.Held.Values);

        preferences.Save(preferences.Current with { QuietHotkey = true });
        Assert.Equal(16, keys.Held.Count);
        preferences.Save(preferences.Current with { QuietHotkey = false });
        Assert.DoesNotContain(Chord("Alt+Shift+Q"), keys.Held.Values);
    });

    [Fact]
    public void TheCompactDockRegistersToo() => With((preferences, keys) =>
    {
        using var host = Host(preferences, keys, fullDock: false);
        Assert.Equal(5, keys.Held.Count);
    });

    [Fact]
    public void TwoRowsCanSwapTheirKeys() => With((preferences, keys) =>
    {
        using var host = Host(preferences, keys);
        preferences.Save(ShortcutActions.Assign(preferences.Current, "overview", Chord("Ctrl+Alt+Right")));
        preferences.Save(ShortcutActions.Assign(preferences.Current, "controlcenter", Chord("Ctrl+Alt+Up")));
        Assert.Equal(15, keys.Held.Count);
        Assert.Empty(host.Failed);
    });

    [Fact]
    public void WhileRecordingEveryShortcutIsReleased() => With((preferences, keys) =>
    {
        using var host = Host(preferences, keys);
        host.Pause();
        Assert.Empty(keys.Held);
        preferences.Save(preferences.Current with { QuietHotkey = true }); // a change from elsewhere must not bring them back
        Assert.Empty(keys.Held);
        host.Resume();
        Assert.Equal(16, keys.Held.Count);
    });

    [Fact]
    public void KeysTakenByAnotherAppAreReportedOnTheirRowAndTriedAgain() => With((preferences, keys) =>
    {
        keys.Elsewhere.Add(Chord("Alt+Shift+Space"));
        keys.Elsewhere.Add(Chord("Alt+Shift+Q"));
        var told = new List<string>();
        using var host = Host(preferences, keys, told: told);
        Assert.Equal(["quicksearch"], host.Failed);
        Assert.Empty(told); // as in 1.2.0, only a shortcut the user switches on says so on screen

        preferences.Save(preferences.Current with { QuietHotkey = true });
        preferences.Save(preferences.Current with { QuietHotkey = true });
        Assert.Equal(["quicksearch", "quiet"], host.Failed.Order());
        Assert.Equal(["quiet"], told); // once, not at every later change of a setting

        keys.Elsewhere.Clear();
        preferences.Save(preferences.Current with { QuietHotkey = true });
        Assert.Empty(host.Failed);
        Assert.Equal(16, keys.Held.Count);
    });

    [Fact]
    public void ProbingSaysWhetherSomeoneElseHasTheKeysAndKeepsNothing() => With((preferences, keys) =>
    {
        keys.Elsewhere.Add(Chord("Ctrl+Alt+F9"));
        using var host = Host(preferences, keys);
        host.Pause();
        Assert.False(host.IsFree(Chord("Ctrl+Alt+F9")));
        Assert.True(host.IsFree(Chord("Alt+Shift+Space"))); // our own, released while recording
        Assert.Empty(keys.Held);
    });

    [Fact]
    public void ClosingReleasesEverything() => With((preferences, keys) =>
    {
        var host = Host(preferences, keys);
        host.Dispose();
        Assert.Empty(keys.Held);
        preferences.Save(preferences.Current with { QuietHotkey = true });
        Assert.Empty(keys.Held);
    });

    [Fact]
    public void AKeyPressRunsTheRowThatHoldsIt() => With((preferences, keys) =>
    {
        using var host = Host(preferences, keys);
        var id = keys.Held.Single(pair => pair.Value == Chord("Ctrl+Alt+Down")).Key;
        Assert.Equal("launcher", host.ActionOf(id)?.Id);
        Assert.Null(host.ActionOf(0x1234));
    });
}
