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
        var container = Guid.NewGuid();
        Assert.Equal(UsbDeviceWatcher.DedupeKey(UsbKind.Audio, @"USB\VID_046D&PID_0A38&MI_00\7&1&0&0000", container),
            UsbDeviceWatcher.DedupeKey(UsbKind.Audio, @"USB\VID_046D&PID_0A38&MI_02\7&2&0&0002", container));
        Assert.NotEqual(UsbDeviceWatcher.DedupeKey(UsbKind.Storage, "A"), UsbDeviceWatcher.DedupeKey(UsbKind.Storage, "B"));
    }

    [Fact]
    public void SameModelAtDifferentPortsKeepsDistinctPhysicalIdentities()
    {
        Assert.NotEqual(UsbDeviceWatcher.DedupeKey(UsbKind.Audio, @"USB\VID_046D&PID_0A38&MI_00\7&1&0&0000"),
            UsbDeviceWatcher.DedupeKey(UsbKind.Audio, @"USB\VID_046D&PID_0A38&MI_00\7&2&0&0000"));
    }

    [Theory]
    [InlineData(null, null, "")]
    [InlineData("  ", " Device ", "Device")]
    [InlineData(" Device name ", "Short name", "Device name")]
    public void UsesAFriendlyNameOnlyWhenItContainsText(string? caption, string? name, string expected) =>
        Assert.Equal(expected, UsbDeviceWatcher.DeviceName(caption, name));

    [Theory]
    [InlineData(0, 620, 1000, 80)] // bottom dock
    [InlineData(0, 0, 1000, 70)] // top bar or dock
    [InlineData(0, 0, 66, 700)] // left dock
    [InlineData(930, 0, 70, 700)] // right dock
    public void ToastsStackWithoutCoveringAVisibleDock(int x, int y, int width, int height)
    {
        var work = new System.Windows.Int32Rect(0, 0, 1000, 700);
        var dock = new System.Windows.Int32Rect(x, y, width, height);
        var first = UsbToast.CardBounds(work, 1, 80, [dock]);
        var second = UsbToast.CardBounds(work, 1, 120, [dock, first]);
        CheckCard(first, work, dock);
        CheckCard(second, work, dock);
        Assert.True(second.Y >= first.Y + first.Height);
    }

    [Fact]
    public void SecondaryMonitorUsesItsOwnCoordinatesAndScale()
    {
        var work = new System.Windows.Int32Rect(-1800, -220, 1800, 1080);
        var result = UsbToast.CardBounds(work, 1.5, 82, []);
        Assert.Equal(new System.Windows.Int32Rect(-534, -205, 510, 123), result);
    }

    private static void CheckCard(System.Windows.Int32Rect card, System.Windows.Int32Rect bounds, System.Windows.Int32Rect obstacle)
    {
        Assert.InRange(card.X, bounds.X, bounds.X + bounds.Width - card.Width);
        Assert.InRange(card.Y, bounds.Y, bounds.Y + bounds.Height - card.Height);
        Assert.True(card.X + card.Width <= obstacle.X || card.X >= obstacle.X + obstacle.Width ||
            card.Y + card.Height <= obstacle.Y || card.Y >= obstacle.Y + obstacle.Height);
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
