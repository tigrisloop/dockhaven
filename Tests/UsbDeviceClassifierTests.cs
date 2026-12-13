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

    [Theory]
    [InlineData("SCSI", "Removable Media", UsbKind.Storage)]
    [InlineData("SCSI", "External hard disk media", UsbKind.Storage)]
    [InlineData("SCSI", "Fixed hard disk media", UsbKind.None)]
    [InlineData("SCSI", null, UsbKind.None)]
    public void UaspDrivesAreStorageOnlyWhenRemovable(string iface, string? media, UsbKind expected) =>
        Assert.Equal(expected, UsbDeviceWatcher.Classify(iface, null, media));

    [Fact]
    public void InterfacesOfOneDeviceShareADedupeKey()
    {
        Assert.Equal(UsbDeviceWatcher.DedupeKey(UsbKind.Audio, @"USB\VID_046D&PID_0A38&MI_00\7&1&0&0000"),
            UsbDeviceWatcher.DedupeKey(UsbKind.Audio, @"USB\VID_046D&PID_0A38&MI_02\7&2&0&0002"));
        Assert.NotEqual(UsbDeviceWatcher.DedupeKey(UsbKind.Storage, "A"), UsbDeviceWatcher.DedupeKey(UsbKind.Storage, "B"));
    }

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
