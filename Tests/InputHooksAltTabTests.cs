using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>
/// Which keys the switcher takes (what Checks.AltTab and Checks.Elevated try with real keys), on made-up events.
/// What it queues is counted and never run, so no overlay opens and no window moves.
/// </summary>
public class InputHooksAltTabTests
{
    private const uint Tab = 0x09, Enter = 0x0D, Shift = 0xA0, Alt = 0xA4, Escape = 0x1B, Arrow = 0x27, F = 0x46, AltDown = 0x20;

    private sealed class World : IDisposable
    {
        internal readonly FakeHooks System = new();
        internal readonly HashSet<int> Down = [];
        internal bool Allowed = true;
        internal int Queued;
        private readonly AltTabSwitcher _switcher;

        internal World(string style = "flip") =>
            _switcher = new AltTabSwitcher(style, System.Host, Down.Contains, () => Allowed, _ => Queued++);

        internal bool Press(uint key, uint flags = AltDown) => System.Key(key, flags: flags);
        internal bool Release(uint key, uint flags = AltDown) => System.Key(key, up: true, flags: flags);

        public void Dispose()
        {
            _switcher.Dispose();
            Assert.False(System.Has(FakeHooks.Keyboard));
            System.Dispose();
        }
    }

    [Fact]
    public void AltTabIsTaken_AndAltReleasedPassesAndPicks()
    {
        using var world = new World();
        Assert.False(world.Press(Alt));
        Assert.True(world.Press(Tab));
        Assert.True(world.Press(Tab));       // held: moves again
        Assert.True(world.Release(Tab));
        Assert.Equal(2, world.Queued);
        Assert.False(world.Release(Alt, 0)); // Alt must never stay held
        Assert.Equal(3, world.Queued);       // the pick
    }

    [Fact]
    public void WhileTheSwitcherIsUpItsKeysAreTaken_AndOthersPass()
    {
        using var world = new World();
        world.Press(Tab);
        foreach (var key in new[] { Arrow, Enter, Escape })
        {
            Assert.True(world.Press(key));
            Assert.True(world.Release(key));
        }
        Assert.False(world.Press(F)); // search is for the grid only
        Assert.False(world.Release(F));
        Assert.False(world.Press(0x41));
        Assert.Equal(4, world.Queued);
    }

    [Fact]
    public void TheGridTakesFForSearch()
    {
        using var world = new World("grid");
        world.Press(Tab);
        Assert.True(world.Press(F));
        Assert.True(world.Release(F));
    }

    [Fact]
    public void ATakenKeyStillHeldAfterAltStaysTaken()
    {
        using var world = new World();
        world.Press(Tab);
        world.Press(Escape);
        world.Release(Alt, 0);
        Assert.True(world.Press(Escape, 0)); // its repeat must not reach the window behind
        Assert.True(world.Release(Escape, 0));
        Assert.False(world.Press(Escape, 0));
    }

    [Theory]
    [InlineData(true, false)]  // Ctrl+Alt+Tab is Windows' own
    [InlineData(false, false)] // an elevated window in front is left to Windows
    public void WindowsKeepsTheShortcut(bool control, bool allowed)
    {
        using var world = new World();
        if (control) world.Down.Add(0x11);
        world.Allowed = control || allowed;
        Assert.False(world.Press(Tab));
        Assert.False(world.Release(Tab));
        Assert.False(world.Press(Escape));
        world.Release(Alt, 0);
        Assert.Equal(0, world.Queued);
    }

    [Fact]
    public void TabWithoutAltAndDockhavensOwnKeysPass()
    {
        using var world = new World();
        Assert.False(world.Press(Tab, 0));
        Assert.False(world.System.Key(Tab, flags: AltDown, extra: WindowsStartKey.InputMarker));
        Assert.Equal(0, world.Queued);
    }

    [Fact]
    public void TypingAllocatesNothing()
    {
        using var world = new World();
        Type(100);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Type(2_500);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        void Type(int times)
        {
            for (var i = 0; i < times; i++)
            {
                world.Press(0x41, 0);
                world.Release(0x41, 0);
                world.Press(Shift, 0);
                world.Release(Shift, 0);
            }
        }
    }
}
