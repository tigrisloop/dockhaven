using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The held key on a made-up keyboard, clock and timer: nothing real is hooked, sent or shown.</summary>
public class ShortcutSheetHostTests
{
    private const uint Left = WindowsStartKey.Left, E = 0x45, Esc = 0x1B, RightCtrl = 0xA3;

    private sealed class World : IDisposable
    {
        internal readonly FakeHooks System = new();
        internal readonly HashSet<int> Down = [];
        internal readonly List<WindowsStartKey.Input[]> Sent = [];
        internal readonly List<int> Armed = [];
        internal readonly List<string> Log = [];
        internal Func<bool>? StillHeld;
        internal long Now = 1000;
        internal bool Blocked, SendFails;
        internal readonly ShortcutSheetHost Host;

        internal World(ShortcutSheetSettings? settings = null)
        {
            Host = new(System.Host, Down.Contains, input => { Sent.Add(input); return SendFails ? 0u : (uint)input.Length; },
                () => Now, Armed.Add, () => Blocked, action => action(),
                held => { StillHeld = held; Log.Add("show"); }, () => Log.Add("letgo"), () => Log.Add("close"));
            Host.Apply(settings ?? new ShortcutSheetSettings(true));
            Log.Clear();
        }

        internal bool Press(uint key)
        {
            var swallowed = System.Key(key);
            Down.Add((int)key); // Windows updates the key's state after the hook has run
            return swallowed;
        }

        internal bool Release(uint key)
        {
            var swallowed = System.Key(key, up: true);
            Down.Remove((int)key);
            return swallowed;
        }

        internal void Wait(int ms)
        {
            Now += ms;
            Host.Elapsed();
        }

        public void Dispose()
        {
            Host.Dispose();
            System.Dispose();
        }
    }

    [Fact]
    public void WhileOffThereIsNoHook()
    {
        using var world = new World(new ShortcutSheetSettings());
        world.Host.Apply(null);
        world.Host.Apply(new ShortcutSheetSettings(Enabled: false, Key: "rctrl"));
        Assert.Equal(0, world.System.Installs);
        Assert.False(world.Host.TookWindowsKey);
    }

    [Fact]
    public void SwitchingOffRemovesTheHookAndClosesTheSheet()
    {
        using var world = new World();
        Assert.True(world.System.Has(FakeHooks.Keyboard));
        world.Press(Left);
        world.Wait(600);
        world.Host.Apply(new ShortcutSheetSettings());
        Assert.False(world.System.Has(FakeHooks.Keyboard));
        Assert.Equal(["show", "letgo"], world.Log);
        Assert.False(world.Host.TookWindowsKey);
    }

    [Fact]
    public void AHeldWindowsKeyShowsTheSheet_AndItsReleaseIsMaskedSoNoStartMenuOpens()
    {
        using var world = new World();
        Assert.False(world.Press(Left)); // the press reaches Windows: Win+something keeps working
        Assert.Equal([600], world.Armed);
        world.Wait(600);
        Assert.Equal(["show"], world.Log);
        Assert.True(world.StillHeld!());

        Assert.True(world.Release(Left));
        Assert.Equal(["show", "letgo"], world.Log);
        var sent = Assert.Single(world.Sent);
        Assert.Equal([0xE8, 0xE8, (int)Left], sent.Select(input => (int)input.Data.Keyboard.VirtualKey));
        Assert.Equal([0u, WindowsStartKey.KeyUp, WindowsStartKey.Extended | WindowsStartKey.KeyUp], sent.Select(input => input.Data.Keyboard.Flags));
        Assert.All(sent, input => Assert.Equal(WindowsStartKey.InputMarker, (uint)input.Data.Keyboard.Extra));
        Assert.False(world.StillHeld!());
    }

    [Fact]
    public void ATapPassesUntouched()
    {
        using var world = new World();
        world.Press(Left);
        world.Now += 100;
        Assert.False(world.Release(Left));
        world.Wait(600);
        Assert.Empty(world.Log);
        Assert.Empty(world.Sent);
    }

    [Fact]
    public void AnEarlyTimerAsksAgain()
    {
        using var world = new World();
        world.Press(Left);
        world.Wait(590);
        Assert.Equal([600, 10], world.Armed);
        Assert.Empty(world.Log);
        world.Wait(10);
        Assert.Equal(["show"], world.Log);
    }

    [Fact]
    public void AnotherShortcutStillWorks_AndClosesTheSheet()
    {
        using var world = new World();
        world.Press(Left);
        world.Wait(600);
        Assert.False(world.Press(E));
        Assert.False(world.Release(E));
        Assert.Equal(["show", "letgo"], world.Log);
        Assert.True(world.Release(Left)); // still masked: no Start menu after the sheet
    }

    [Theory]
    [InlineData(0x10)] // Shift
    [InlineData(0x11)] // Ctrl
    [InlineData(0x12)] // Alt
    [InlineData(0x5C)] // the other Windows key
    public void WithAModifierHeldNothingShows(int modifier)
    {
        using var world = new World();
        world.Down.Add(modifier);
        world.Press(Left);
        world.Wait(600);
        Assert.Empty(world.Log);
    }

    [Theory]
    [InlineData(0x01)]
    [InlineData(0x02)]
    [InlineData(0x04)]
    public void WhileAMouseButtonIsHeldNothingShows(int button)
    {
        using var world = new World();
        world.Press(Left);
        world.Down.Add(button);
        world.Wait(600);
        Assert.Empty(world.Log);
        Assert.False(world.Release(Left));
    }

    [Fact]
    public void WhenAFullScreenAppRunsOrTheSessionIsAwayNothingShows()
    {
        using var world = new World { Blocked = true };
        world.Press(Left);
        world.Wait(600);
        Assert.Empty(world.Log);
        Assert.False(world.Release(Left));
    }

    [Fact]
    public void WhenTheReleaseCannotBeSentItPasses_SoTheKeyNeverStaysDown()
    {
        using var world = new World { SendFails = true };
        world.Press(Left);
        world.Wait(600);
        Assert.False(world.Release(Left));
    }

    [Fact]
    public void RightCtrlIsReleasedAsUsual()
    {
        using var world = new World(new ShortcutSheetSettings(true, "rctrl", 1000));
        world.Press(RightCtrl);
        Assert.Equal([1000], world.Armed);
        world.Wait(1000);
        Assert.False(world.Release(RightCtrl));
        Assert.Equal(["show", "letgo"], world.Log);
        Assert.Empty(world.Sent);
        Assert.False(world.Host.TookWindowsKey);
    }

    [Fact]
    public void ALockClosesTheSheet_AndTheNextHoldWorks()
    {
        using var world = new World();
        world.Press(Left);
        world.Wait(600);
        world.Host.Reset(); // the lock screen takes the release
        world.Down.Clear();
        Assert.Equal(["show", "letgo"], world.Log);
        world.Press(Left);
        world.Wait(600);
        Assert.Equal(["show", "letgo", "show"], world.Log);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheStartKeyStaysQuietAfterTheSheet_InEitherOrderOfTheTwo(bool startFirst) => Sta.Run(() =>
    {
        using var system = new FakeHooks();
        var down = new HashSet<int>();
        ShortcutSheetHost? sheet = null;
        long now = 0;
        var opened = 0;
        WindowsStartKey Start() => new(Dispatcher.CurrentDispatcher, () => sheet?.TookWindowsKey != true, () => opened++, true, system.Host,
            input => (uint)input.Length, down.Contains);
        ShortcutSheetHost Sheet()
        {
            var host = new ShortcutSheetHost(system.Host, down.Contains, input => (uint)input.Length, () => now, _ => { }, () => false,
                action => action(), _ => { }, () => { }, () => { });
            host.Apply(new ShortcutSheetSettings(true));
            return host;
        }
        WindowsStartKey start;
        if (startFirst) (start, sheet) = (Start(), Sheet());
        else (sheet, start) = (Sheet(), Start());
        using var one = start;
        using var two = sheet;

        bool Stroke(int held)
        {
            system.Key(Left);
            down.Add((int)Left);
            now += held;
            sheet.Elapsed();
            var swallowed = system.Key(Left, up: true);
            down.Clear();
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
            return swallowed;
        }

        Assert.True(Stroke(held: 700));
        Assert.Equal(0, opened);
        Assert.True(Stroke(held: 100)); // the next tap opens Start as before
        Assert.Equal(1, opened);
    });

    [Theory]
    [InlineData("win", Left)]
    [InlineData("rctrl", RightCtrl)]
    public void EscClosesAHeldSheet_AndReachesNoApp(string setting, uint held)
    {
        using var world = new World(new ShortcutSheetSettings(true, setting));
        world.Press(held);
        world.Wait(600);
        Assert.True(world.Press(Esc));
        Assert.True(world.Press(Esc)); // a held Esc repeats
        Assert.True(world.Release(Esc));
        Assert.Equal(["show", "close"], world.Log);

        Assert.False(world.Press(held)); // the key repeats: the sheet does not come back
        world.Wait(600);
        Assert.Equal(["show", "close"], world.Log);
        Assert.False(world.Press(Esc)); // nothing of ours is left to close
        Assert.False(world.Release(Esc));

        var windows = setting == "win";
        Assert.Equal(windows, world.Release(held)); // a Windows key stays masked, so no Start menu opens
        Assert.Equal(windows ? 1 : 0, world.Sent.Count);
        Assert.Equal(windows, world.Host.TookWindowsKey);
        world.Press(held);
        world.Wait(600);
        Assert.Equal(["show", "close", "letgo", "show"], world.Log);
    }

    [Theory]
    [InlineData("win", Left)]
    [InlineData("rctrl", RightCtrl)]
    public void TheReleaseOfAKeptEscIsKept_AlsoAfterTheHeldKeyIsGone(string setting, uint held)
    {
        using var world = new World(new ShortcutSheetSettings(true, setting));
        world.Press(held);
        world.Wait(600);
        Assert.True(world.Press(Esc));
        world.Release(held);
        Assert.True(world.Press(Esc)); // still the same Esc, repeating
        Assert.True(world.Release(Esc));
        Assert.False(world.Press(Esc));
        Assert.False(world.Release(Esc));
    }

    [Fact]
    public void EscPassesUnlessAHeldSheetIsShowing()
    {
        using var world = new World();
        world.Press(Left); // before the sheet: Win+Esc is Windows' own
        Assert.False(world.Press(Esc));
        Assert.False(world.Release(Esc));
        world.Release(Left);

        world.Press(Left);
        world.Wait(600);
        world.Down.Remove((int)Left); // the release got lost (a prompt, a remote desktop)
        Assert.False(world.Press(Esc));
        Assert.False(world.Release(Esc));
    }

    [Theory]
    [InlineData("win", Left)]
    [InlineData("rctrl", RightCtrl)]
    public void AnEscTheAppAlreadyHasStaysTheApps(string setting, uint held)
    {
        using var world = new World(new ShortcutSheetSettings(true, setting));
        Assert.False(world.Press(Esc)); // Esc first, then the key that shows the sheet
        world.Press(held);
        world.Wait(600);
        Assert.False(world.Press(Esc)); // its repeat
        Assert.False(world.Release(Esc)); // the app gets the release of the press it has
        Assert.DoesNotContain("close", world.Log);
    }

    [Theory]
    [InlineData(false)] // switched off
    [InlineData(true)] // another hold time
    public void AChangeOfSettingsWhileAKeptEscIsHeld_KeepsItsReleaseToo(bool stillOn)
    {
        using var world = new World();
        world.Press(Left);
        world.Wait(600);
        Assert.True(world.Press(Esc));
        world.Host.Apply(new ShortcutSheetSettings(stillOn, HoldMs: 800));
        Assert.True(world.Press(Esc)); // still repeating
        Assert.True(world.Release(Esc));
        Assert.Equal(stillOn, world.System.Has(FakeHooks.Keyboard));
        Assert.False(world.Press(Esc));
        Assert.False(world.Release(Esc));
    }

    [Theory]
    [InlineData(true)] // a lock
    [InlineData(false)] // the app closing
    public void SwitchedOffWithAKeptEscHeld_AResetOrTheEndRemovesTheHook(bool reset)
    {
        using var world = new World();
        world.Press(Left);
        world.Wait(600);
        Assert.True(world.Press(Esc));
        world.Host.Apply(null);
        Assert.True(world.System.Has(FakeHooks.Keyboard)); // waiting for the release
        if (reset) world.Host.Reset();
        else world.Host.Dispose();
        Assert.False(world.System.Has(FakeHooks.Keyboard));
    }

    [Fact]
    public void ALockForgetsAKeptEsc()
    {
        using var world = new World();
        world.Press(Left);
        world.Wait(600);
        Assert.True(world.Press(Esc));
        world.Host.Reset(); // the lock screen takes both releases
        world.Down.Clear();
        Assert.False(world.Press(Esc));
    }

    [Theory]
    [InlineData(null, "win", 0, 300)]
    [InlineData("lalt", "win", 9999, 3000)]
    [InlineData("rctrl", "rctrl", 1000, 1000)]
    public void SettingsFromAFileArePutIntoRange(string? key, string expected, int ms, int expectedMs)
    {
        var clean = new ShortcutSheetSettings(true, key!, ms).Clean();
        Assert.Equal((true, expected, expectedMs), (clean.Enabled, clean.Key, clean.HoldMs));
    }
}
