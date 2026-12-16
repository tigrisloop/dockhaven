using System.Windows.Threading;

namespace Dockhaven.Services.Widgets;

/// <summary>
/// Every battery the PC can report in one list: the Bluetooth devices from <see cref="BluetoothBatteries"/> (the only Bluetooth reader there is)
/// and the laptop's own battery. A device that does not report a level is not listed, never shown with a guessed number.
/// The phone joins this list when the phone bridge (feature 3) is paired.
/// </summary>
public static class DeviceBatteryHub
{
    public const string LaptopKind = "laptop";

    public static async Task<IReadOnlyList<DeviceBattery>> ReadAsync()
    {
        var list = new List<DeviceBattery>();
        if (BatteryStatus.Read() is { } laptop) list.Add(new DeviceBattery(LaptopName, laptop.Percent, LaptopKind));
        list.AddRange(await BluetoothBatteries.ReadAsync());
        return list;
    }

    /// <summary>Name shown for the built-in battery (the same in every language: it is the PC's own).</summary>
    public static string LaptopName => UiText.Get("BatteryLaptop");

    public static bool IsCharging(DeviceBattery device) => device.Kind == LaptopKind && BatteryStatus.Read() is { } state && (state.Charging || state.OnAc);
}

/// <summary>
/// One alert per device per discharge: a device alerts when it first falls to the threshold or below, and may alert again only after it
/// has risen above the threshold (charged) or was seen charging. Pure, so it can be tested.
/// </summary>
public sealed class LowBatteryTracker
{
    private readonly HashSet<string> _alerted = [];

    public bool Check(string id, int percent, bool charging, int threshold)
    {
        if (threshold <= 0) { _alerted.Clear(); return false; }
        if (charging || percent > threshold + 5) { _alerted.Remove(id); return false; }
        if (percent > threshold) return false; // in the 5-point band above: neither alerts nor re-arms (no flapping)
        return _alerted.Add(id);
    }
}

/// <summary>Checks the batteries every 3 minutes while a low-battery level is set (0 = off) and shows one message per device per discharge.</summary>
internal sealed class LowBatteryWatcher : IDisposable
{
    private readonly ApplicationPreferences _preferences;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(3) };
    private readonly LowBatteryTracker _tracker = new();
    private bool _reading;

    public LowBatteryWatcher(ApplicationPreferences preferences)
    {
        _preferences = preferences;
        _timer.Tick += async (_, _) => await CheckAsync();
        preferences.Changed += (_, _) => Sync();
        Sync();
    }

    private int Threshold => Math.Clamp(_preferences.Current.LowBatteryAlert, 0, 50);

    private void Sync()
    {
        if (Threshold > 0) { if (!_timer.IsEnabled) { _timer.Start(); _ = CheckAsync(); } }
        else { _timer.Stop(); _tracker.Check("", 100, false, 0); }
    }

    private async Task CheckAsync()
    {
        if (_reading || Threshold == 0) return;
        _reading = true;
        try
        {
            foreach (var device in await DeviceBatteryHub.ReadAsync())
                if (_tracker.Check(device.Name, device.Percent, DeviceBatteryHub.IsCharging(device), Threshold))
                    Dockhaven.Widgets.Ui.ShowHud("IconBattery", UiText.Format("BatteryLowAlert", device.Name, device.Percent));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write("Low battery check: " + ex.Message);
        }
        finally { _reading = false; }
    }

    public void Dispose() => _timer.Stop();
}
