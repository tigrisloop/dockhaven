using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The rules of the Windows key (what Checks.StartKey tries with real keys), on made-up events.</summary>
public class InputHooksStartKeyTests
{
    private const uint Left = WindowsStartKey.Left, Right = WindowsStartKey.Right;

    private sealed class World : IDisposable
    {
        internal readonly FakeHooks System = new();
        internal readonly Dispatcher Dispatcher = Dispatcher.CurrentDispatcher;
        internal readonly List<WindowsStartKey.Input[]> Sent = [];
        internal readonly HashSet<int> Down = [];
        internal bool Enabled = true, SendFails;
        internal int Opened;

        internal WindowsStartKey Bind(bool on = true) => new(Dispatcher, () => Enabled, () => Opened++, on, System.Host,
            input => { Sent.Add(input); return SendFails ? 0u : (uint)input.Length; }, Down.Contains);

        internal bool Tap(uint key)
        {
            var down = System.Key(key);
            var up = System.Key(key, up: true);
            Assert.False(down); // the press always reaches Windows: Win+something must keep working
            return up;
        }

        internal void Run() => Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
        public void Dispose() => System.Dispose();
    }

    [Fact]
    public void ATapOfEitherWindowsKeyOpensStart_AndTheShellDoesNotSeeATap() => Sta.Run(() =>
    {
        using var world = new World();
        using var key = world.Bind();
        foreach (var win in new[] { Left, Right })
        {
            Assert.True(world.Tap(win));
            var sent = world.Sent[^1];
            Assert.Equal([0xE8, 0xE8, (int)win], sent.Select(input => (int)input.Data.Keyboard.VirtualKey));
            Assert.Equal([0u, WindowsStartKey.KeyUp, WindowsStartKey.Extended | WindowsStartKey.KeyUp], sent.Select(input => input.Data.Keyboard.Flags));
            Assert.All(sent, input => Assert.Equal(WindowsStartKey.InputMarker, (uint)input.Data.Keyboard.Extra));
        }
        Assert.Equal(0, world.Opened); // queued, never run inside the hook
        world.Run();
        Assert.Equal(2, world.Opened);
    });

    [Fact]
    public void WinAndAnotherKeyOpensNothing_AlsoWhenSomebodySwallowsThatKey() => Sta.Run(() =>
    {
        using var world = new World();
        using var other = world.System.Host.Keyboard(static (in HookKey k) => k.Vk == 0x31);
        using var key = world.Bind();
        foreach (var second in new uint[] { 0x52, 0x31 })
        {
            Assert.False(world.System.Key(Left));
            world.System.Key(second);
            world.System.Key(second, up: true);
            Assert.False(world.System.Key(Left, up: true));
        }
        world.Run();
        Assert.Equal(0, world.Opened);
        Assert.Empty(world.Sent);
    });

    [Fact]
    public void AHeldModifierOrTheOtherWindowsKeyStopsTheTap() => Sta.Run(() =>
    {
        using var world = new World();
        using var key = world.Bind();
        foreach (var held in new[] { 0x10, 0x11, 0x12, (int)Right })
        {
            world.Down.Add(held);
            Assert.False(world.Tap(Left));
            world.Down.Clear();
        }
        Assert.True(world.Tap(Left));
    });

    [Fact]
    public void WhenItIsNotWantedOrTheInputCannotBeSentTheReleasePasses() => Sta.Run(() =>
    {
        using var world = new World();
        using var key = world.Bind();
        world.Enabled = false;
        Assert.False(world.Tap(Left));
        world.Enabled = true;
        world.SendFails = true;
        Assert.False(world.Tap(Left));
        world.Run();
        Assert.Equal(0, world.Opened);
    });

    [Fact]
    public void WithTheFeatureOffThereIsNoHook() => Sta.Run(() =>
    {
        using var world = new World();
        using var key = world.Bind(on: false);
        Assert.Equal(0, world.System.Installs);

        key.Listen(true);
        key.Listen(true);
        Assert.True(world.System.Has(FakeHooks.Keyboard));
        Assert.True(world.Tap(Left));
        key.Listen(false);
        Assert.False(world.System.Has(FakeHooks.Keyboard));
    });

    [Fact]
    public void AWindowsKeyHeldWhileTheFeatureWasOffIsForgotten() => Sta.Run(() =>
    {
        using var world = new World();
        using var key = world.Bind();
        world.System.Key(Left);
        key.Listen(false);
        key.Listen(true);
        Assert.False(world.System.Key(Left, up: true));
    });
}
