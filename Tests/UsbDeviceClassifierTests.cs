using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class UsbDeviceClassifierTests
{
    [Theory]
    [InlineData("USB", null, UsbKind.Storage)]
    [InlineData("usb", "DiskDrive", UsbKind.Storage)]
    [InlineData(null, "WPD", UsbKind.Phone)]
    [InlineData(null, "MEDIA", UsbKind.Audio)]
    [InlineData(null, "HIDClass", UsbKind.None)]
    [InlineData("IDE", null, UsbKind.None)]
    [InlineData(null, null, UsbKind.None)]
    public void ClassifiesByInterfaceAndClass(string? iface, string? cls, UsbKind expected) =>
        Assert.Equal(expected, UsbDeviceWatcher.Classify(iface, cls));

    [Fact]
    public void RepeatsInsideTheWindowAreIgnoredAndLaterOnesAreNot()
    {
        var seen = new Dictionary<string, DateTime>();
        var t = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        var window = TimeSpan.FromSeconds(5);
        Assert.False(UsbDeviceWatcher.IsRepeat(seen, "A", t, window));
        Assert.True(UsbDeviceWatcher.IsRepeat(seen, "A", t.AddSeconds(2), window));
        Assert.False(UsbDeviceWatcher.IsRepeat(seen, "B", t.AddSeconds(2), window));
        Assert.False(UsbDeviceWatcher.IsRepeat(seen, "A", t.AddSeconds(6), window));
    }
}
