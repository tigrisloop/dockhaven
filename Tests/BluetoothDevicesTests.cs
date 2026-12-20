using Dockhaven.Services.Widgets;

namespace Dockhaven.Tests;

public class BluetoothDevicesTests
{
    [Fact]
    public void ClassicAndLowEnergyEntriesOfOneDeviceBecomeOneRow()
    {
        var merged = BluetoothBatteries.Merge(
        [
            new("Sony WH-1000XM5", "AABBCC001122", false),
            new("Sony WH-1000XM5", "AABBCC001122", true),
            new("MX Master 3", "112233445566", false),
        ], new Dictionary<string, int> { ["AABBCC001122"] = 80 });

        Assert.Equal(2, merged.Count);
        Assert.Equal("Sony WH-1000XM5", merged[0].Name);   // connected first
        Assert.True(merged[0].Connected);
        Assert.Equal(80, merged[0].Percent);
        Assert.Null(merged[1].Percent);                      // unknown level stays unknown
    }

    [Fact]
    public void ThisPcAndUnnamedEntriesAreLeftOut()
    {
        var merged = BluetoothBatteries.Merge(
        [
            new("This PC", "000000000001", true),
            new("", "000000000002", true),
            new("   ", "000000000003", false),
            new("Keyboard K380", "000000000004", false),
        ], new Dictionary<string, int>());

        Assert.Equal(["Keyboard K380"], merged.Select(device => device.Name));
    }

    [Fact]
    public void DevicesWithoutAnAddressAreKeptByName()
    {
        var merged = BluetoothBatteries.Merge([new("Speaker", "", false), new("Speaker", "", true)], new Dictionary<string, int>());
        Assert.Single(merged);
        Assert.True(merged[0].Connected);
    }
}
