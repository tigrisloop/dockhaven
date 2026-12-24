using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>The volume and mute keys on made-up events; the volume of this PC is never touched.</summary>
public class InputHooksVolumeKeysTests
{
    private const uint Mute = 0xAD, Down = 0xAE, Up = 0xAF;

    [Fact]
    public void TheVolumeKeysAreTaken_PressAndRelease_AndOnlyThePressChangesTheVolume()
    {
        using var system = new FakeHooks();
        var changed = new List<uint>();
        using var keys = new VolumeKeys(() => true, on: true, system.Host, changed.Add);
        foreach (var key in new[] { Mute, Down, Up })
        {
            Assert.True(system.Key(key));
            Assert.True(system.Key(key, up: true));
        }
        Assert.Equal([Mute, Down, Up], changed);
        Assert.False(system.Key(0x41));
        Assert.False(system.Key(0xB3)); // play/pause is not ours
    }

    [Fact]
    public void WhenTheDockCannotShowItTheKeysGoToWindows()
    {
        using var system = new FakeHooks();
        var changed = new List<uint>();
        using var keys = new VolumeKeys(() => false, on: true, system.Host, changed.Add);
        Assert.False(system.Key(Up));
        Assert.False(system.Key(Up, up: true));
        Assert.Empty(changed);
    }

    [Fact]
    public void WithTheFeatureOffThereIsNoHook()
    {
        using var system = new FakeHooks();
        var keys = new VolumeKeys(() => true, on: false, system.Host, static _ => { });
        Assert.Equal(0, system.Installs);
        keys.Listen(true);
        keys.Listen(true);
        Assert.True(system.Has(FakeHooks.Keyboard));
        Assert.True(system.Key(Up));
        keys.Listen(false);
        Assert.False(system.Has(FakeHooks.Keyboard));
        keys.Listen(true);
        keys.Dispose();
        Assert.False(system.Has(FakeHooks.Keyboard));
    }
}
