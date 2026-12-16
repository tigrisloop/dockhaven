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
    public void ListingRealDevicesIsReadOnlyAndHasAtMostOneDefault()
    {
        var list = AudioOutputs.List(out var problem);
        Console.WriteLine($"outputs: {string.Join(" | ", list.Select(o => (o.IsDefault ? "* " : "") + o.Name))} problem={problem}");
        Assert.True(list.Count(o => o.IsDefault) <= 1);
    }
}
