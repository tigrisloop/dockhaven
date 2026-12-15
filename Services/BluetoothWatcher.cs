using System.Windows.Threading;
using Dockhaven.Services.Widgets;
using Windows.Devices.Enumeration;

namespace Dockhaven.Services;

/// <summary>
/// Decides when a Bluetooth device "just connected" so a toast is shown once: not for devices that were already connected when
/// Dockhaven started, not for a device that flickers on and off, and not twice for one device (classic and low-energy entries of
/// one gadget share an address).
/// </summary>
internal sealed class BluetoothArrivals
{
    internal static readonly TimeSpan Settle = TimeSpan.FromSeconds(4), Debounce = TimeSpan.FromSeconds(20);
    private readonly Dictionary<string, bool> _connected = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _lastAnnounced = new(StringComparer.OrdinalIgnoreCase);
    private DateTime? _readyAt;

    /// <summary>The first listing is done (every device already connected has been seen). Arrivals count from <see cref="Settle"/> later.</summary>
    internal void EnumerationCompleted(DateTime now) => _readyAt ??= now;

    /// <summary>A device was listed or changed. Returns true when this is a new connection worth a toast.</summary>
    internal bool Changed(string key, bool connected, DateTime now)
    {
        var was = _connected.GetValueOrDefault(key);
        _connected[key] = connected;
        if (!connected || was) return false;
        if (_readyAt is not { } ready || now - ready < Settle) return false;      // startup: devices already connected are not announced
        if (_lastAnnounced.TryGetValue(key, out var last) && now - last < Debounce) return false;
        _lastAnnounced[key] = now;
        return true;
    }

    internal void Forget(string key) { _connected.Remove(key); }
}

/// <summary>
/// Listens to Windows' own list of paired Bluetooth devices (classic and low energy) and announces a connection with the USB toast
/// card: name, kind and, when Windows knows it, the battery level. Only paired devices; nothing is sent anywhere.
/// </summary>
internal static class BluetoothWatcher
{
    private static DeviceWatcher? _watcher;
    private static Dispatcher? _dispatcher;
    private static Func<bool>? _enabled;
    private static BluetoothArrivals _arrivals = new();
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    private const string IsConnected = "System.Devices.Aep.IsConnected";

    internal static void Start(Dispatcher dispatcher, Func<bool> enabled)
    {
        _enabled = enabled;
        if (_watcher is not null) return;
        _dispatcher = dispatcher;
        try
        {
            _arrivals = new BluetoothArrivals();
            // Paired Bluetooth (classic) and Bluetooth LE endpoints.
            var filter = "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\")"
                + " AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True";
            var watcher = DeviceInformation.CreateWatcher(filter, [IsConnected, "System.Devices.Aep.DeviceAddress"], DeviceInformationKind.AssociationEndpoint);
            watcher.Added += (_, device) => Seen(device.Id, device.Name, device.Properties, device.Properties.TryGetValue("System.Devices.Aep.DeviceAddress", out var a) ? a as string : null);
            watcher.Updated += (_, update) => Seen(update.Id, null, update.Properties, null);
            watcher.EnumerationCompleted += (_, _) => _arrivals.EnumerationCompleted(DateTime.UtcNow);
            watcher.Removed += (_, update) => _arrivals.Forget(update.Id);
            watcher.Start();
            _watcher = watcher;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Write($"Bluetooth watcher: {ex.Message}");
        }
    }

    internal static void Stop()
    {
        var watcher = _watcher;
        _watcher = null;
        _dispatcher = null;
        if (watcher is null) return;
        try
        {
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    private static void Seen(string id, string? name, IReadOnlyDictionary<string, object> properties, string? address)
    {
        if (name is { Length: > 0 }) lock (Names) Names[id] = name.Trim();
        if (!properties.TryGetValue(IsConnected, out var value) || value is not bool connected) return;
        var key = address is { Length: > 0 } ? address.Replace(":", "").ToUpperInvariant() : id;
        if (!_arrivals.Changed(key, connected, DateTime.UtcNow)) return;
        string display;
        lock (Names) display = Names.GetValueOrDefault(id) ?? "";
        _dispatcher?.BeginInvoke(() => Announce(key, display));
    }

    private static async void Announce(string key, string name)
    {
        if (_enabled?.Invoke() != true || name.Length == 0 || NotificationBanner.IsFullScreenAppInFront()) return;
        // Windows adds the battery level a moment after the link comes up: look twice before giving up on it.
        DeviceBattery? battery = null;
        try
        {
            foreach (var wait in new[] { 2, 4 })
            {
                await Task.Delay(TimeSpan.FromSeconds(wait));
                battery = (await BluetoothBatteries.ReadAsync()).FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
                if (battery is not null) break;
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write($"Bluetooth battery: {ex.Message}");
        }
        if (_enabled?.Invoke() != true) return;
        UsbToast.Show(new UsbArrival(UsbKind.Bluetooth, name, "bluetooth:" + key, Detail: ToastDetail(battery?.Kind ?? BluetoothBatteries.KindOf(name, ""), battery?.Percent)));
    }

    /// <summary>"headphones|80": the kind of device and its battery percent (or nothing), read by the toast.</summary>
    internal static string ToastDetail(string kind, int? percent) => kind + "|" + (percent is { } p ? Math.Clamp(p, 0, 100).ToString(System.Globalization.CultureInfo.InvariantCulture) : "");

    internal static (string Kind, int? Percent) ParseDetail(string? detail)
    {
        var parts = (detail ?? "").Split('|');
        var kind = parts.Length > 0 && parts[0] is "mouse" or "keyboard" or "headphones" ? parts[0] : "other";
        return (kind, parts.Length > 1 && int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var percent) && percent <= 100 ? percent : null);
    }
}
