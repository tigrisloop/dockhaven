using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class BluetoothToastTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void DevicesAlreadyConnectedAtStartAreNotAnnounced()
    {
        var arrivals = new BluetoothArrivals();
        Assert.False(arrivals.Changed("mouse", true, T0));
        arrivals.EnumerationCompleted(T0.AddSeconds(1));
        Assert.False(arrivals.Changed("mouse", true, T0.AddSeconds(30)));   // unchanged state, still the same connection
    }

    [Fact]
    public void ADeviceThatConnectsDuringTheSettleTimeIsNotAnnounced()
    {
        var arrivals = new BluetoothArrivals();
        arrivals.EnumerationCompleted(T0);
        Assert.False(arrivals.Changed("pods", true, T0.AddSeconds(2)));
    }

    [Fact]
    public void AReconnectionAfterTheSettleTimeIsAnnouncedOnce()
    {
        var arrivals = new BluetoothArrivals();
        arrivals.EnumerationCompleted(T0);
        Assert.False(arrivals.Changed("pods", false, T0.AddSeconds(1)));
        Assert.True(arrivals.Changed("pods", true, T0.AddSeconds(60)));
        Assert.False(arrivals.Changed("pods", true, T0.AddSeconds(61)));    // an update for the same connection
    }

    [Fact]
    public void AFlickeringConnectionIsDebounced()
    {
        var arrivals = new BluetoothArrivals();
        arrivals.EnumerationCompleted(T0);
        Assert.True(arrivals.Changed("pods", true, T0.AddSeconds(60)));
        arrivals.Changed("pods", false, T0.AddSeconds(65));
        Assert.False(arrivals.Changed("pods", true, T0.AddSeconds(70)));    // 10 s after the last toast
        arrivals.Changed("pods", false, T0.AddSeconds(75));
        Assert.True(arrivals.Changed("pods", true, T0.AddSeconds(100)));
    }

    [Fact]
    public void DevicesAreTrackedSeparately()
    {
        var arrivals = new BluetoothArrivals();
        arrivals.EnumerationCompleted(T0);
        Assert.True(arrivals.Changed("A", true, T0.AddSeconds(60)));
        Assert.True(arrivals.Changed("B", true, T0.AddSeconds(61)));
    }

    [Theory]
    [InlineData("headphones", 80, "headphones|80")]
    [InlineData("mouse", null, "mouse|")]
    [InlineData("keyboard", 250, "keyboard|100")]
    [InlineData("keyboard", -5, "keyboard|0")]
    public void DetailRoundTrips(string kind, int? percent, string text)
    {
        Assert.Equal(text, BluetoothWatcher.ToastDetail(kind, percent));
        var (parsedKind, parsedPercent) = BluetoothWatcher.ParseDetail(text);
        Assert.Equal(kind, parsedKind);
        Assert.Equal(percent is null ? null : Math.Clamp(percent.Value, 0, 100), parsedPercent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("toaster|abc")]
    [InlineData("mouse|101")]
    [InlineData("mouse|-4")]
    public void BadDetailFallsBackToSafeValues(string? text)
    {
        var (kind, percent) = BluetoothWatcher.ParseDetail(text);
        Assert.Contains(kind, new[] { "other", "mouse" });
        Assert.Null(percent);
    }

    [Fact]
    public void ConnectedPeripheralListExcludesThisComputer()
    {
        Assert.True(Dockhaven.Services.Widgets.BluetoothBatteries.IsLocalDevice("this pc"));
        Assert.True(Dockhaven.Services.Widgets.BluetoothBatteries.IsLocalDevice(Environment.MachineName));
        Assert.False(Dockhaven.Services.Widgets.BluetoothBatteries.IsLocalDevice("Wireless Headphones"));
    }
}
