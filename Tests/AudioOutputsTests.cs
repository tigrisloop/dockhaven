using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class AudioOutputsTests
{
    private static AudioOutput O(string name, bool isDefault = false) => new("id-" + name, name, isDefault);

    [Fact]
    public void BluetoothHeadsetShowsOnce()
    {
        var list = AudioOutputs.HideHandsFreeTwins([O("Speakers (Realtek)"), O("Headphones (WH-1000XM5)"), O("Headset (WH-1000XM5 Hands-Free)")]);
        Assert.Equal(2, list.Count);
        Assert.DoesNotContain(list, o => o.Name.Contains("Hands-Free"));
    }

    [Fact]
    public void HandsFreeAloneIsKept() =>
        Assert.Single(AudioOutputs.HideHandsFreeTwins([O("Headset (Buds Hands-Free)")]));

    [Fact]
    public void DefaultHandsFreeIsNeverHidden() =>
        Assert.Equal(2, AudioOutputs.HideHandsFreeTwins([O("Headphones (Buds)"), O("Headset (Buds Hands-Free)", true)]).Count);

    [Fact]
    public void DifferentDevicesAreNotMerged() =>
        Assert.Equal(2, AudioOutputs.HideHandsFreeTwins([O("Headphones (A)"), O("Headset (B Hands-Free)")]).Count);

    [Fact]
    public void RefusesEmptyOrHugeIds()
    {
        Assert.NotNull(AudioOutputs.SetDefault(""));
        Assert.NotNull(AudioOutputs.SetDefault(new string('x', 500)));
    }

    [Fact]
    public void ListingRealDevicesIsReadOnlyAndHasAtMostOneDefault() => Sta.Run(() =>
    {
        // The volume watcher holds the device list for as long as the dock runs. .NET then hands its wrapper to everybody who asks for the
        // same Windows object, and a list made through a [ComImport] class failed with "Specified cast is not valid".
        var held = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!);
        var list = AudioOutputs.List(out var problem);
        using (new MicLevel()) { }
        GC.KeepAlive(held);
        Assert.DoesNotContain("cast", problem ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.True(list.Count(o => o.IsDefault) <= 1);
        Assert.All(list, o => Assert.False(string.IsNullOrWhiteSpace(o.Id) || string.IsNullOrWhiteSpace(o.Name)));
    });

    /// <summary>
    /// Switches the real default output and puts every role back at once. It changes the sound of whoever runs it for a moment, so it only
    /// runs when asked: DOCKHAVEN_AUDIO_SWITCH=1.
    /// </summary>
    [Fact]
    public void SwitchingTheRealOutputWorksAndIsPutBack() => Sta.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("DOCKHAVEN_AUDIO_SWITCH") != "1") return;
        var before = AudioOutputs.Roles.Select(AudioOutputs.DefaultId).ToArray();
        var other = AudioOutputs.List(out _).First(o => !before.Contains(o.Id));
        string? problem;
        string?[] during;
        try
        {
            problem = AudioOutputs.SetDefault(other.Id);
            during = AudioOutputs.Roles.Select(AudioOutputs.DefaultId).ToArray();
        }
        finally
        {
            for (var i = 0; i < before.Length; i++) if (before[i] is { } id) AudioOutputs.SetDefault(id, AudioOutputs.Roles[i]);
        }
        Assert.Null(problem);
        Assert.All(during, id => Assert.Equal(other.Id, id));
        Assert.Equal(before, AudioOutputs.Roles.Select(AudioOutputs.DefaultId).ToArray());
    });
}
