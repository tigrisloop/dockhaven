using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Dockhaven.Services;

public enum UsbKind { None, Storage, Phone, Audio, Bluetooth }

/// <summary>A USB device that just arrived. <paramref name="PnpId"/> identifies the physical disk for storage devices.</summary>
internal sealed record UsbArrival(UsbKind Kind, string Name, string PnpId, Guid? Container = null, string? Detail = null);

/// <summary>Announces new USB drives, phones and headsets. Devices already connected at startup are never announced.</summary>
internal static class UsbDeviceWatcher
{
    private static readonly TimeSpan ArrivalWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReconnectWindow = TimeSpan.FromSeconds(2);
    private static readonly List<ManagementEventWatcher> Watchers = [];
    private static readonly Dictionary<string, DateTime> Recent = new(StringComparer.OrdinalIgnoreCase);
    private static Dispatcher? _dispatcher;
    private static int _generation;

    /// <summary>Raised on the UI thread once per arriving device.</summary>
    internal static event Action<UsbArrival>? Arrived;
    internal static event Action<string>? StorageRemoved;

    internal static UsbKind Classify(string? interfaceType, string? pnpClass, string? mediaType = null)
    {
        if (string.Equals(interfaceType, "USB", StringComparison.OrdinalIgnoreCase)) return UsbKind.Storage;
        // Drives on the UASP stack report SCSI as their interface; Windows still marks them removable or external.
        if (string.Equals(interfaceType, "SCSI", StringComparison.OrdinalIgnoreCase) &&
            mediaType is not null && (mediaType.Equals("Removable Media", StringComparison.OrdinalIgnoreCase) ||
                                      mediaType.Equals("External hard disk media", StringComparison.OrdinalIgnoreCase))) return UsbKind.Storage;
        if (string.Equals(pnpClass, "WPD", StringComparison.OrdinalIgnoreCase)) return UsbKind.Phone;
        if (string.Equals(pnpClass, "MEDIA", StringComparison.OrdinalIgnoreCase)) return UsbKind.Audio;
        return UsbKind.None;
    }

    /// <summary>True when the same device id was already seen within <paramref name="window"/>; records it otherwise.</summary>
    internal static bool IsRepeat(IDictionary<string, DateTime> seen, string id, DateTime now, TimeSpan window)
    {
        foreach (var old in seen.Where(pair => now - pair.Value > window).Select(pair => pair.Key).ToList()) seen.Remove(old);
        if (seen.ContainsKey(id)) return true;
        seen[id] = now;
        return false;
    }

    /// <summary>Kept for the old test and settings text: there is no polling any more, the scan runs only after Windows reports a device change.</summary>
    internal const int PollSeconds = 10;

    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(1500);
    private static System.Windows.Interop.HwndSource? _window;
    private static DispatcherTimer? _timer;
    private static Dictionary<string, (UsbKind Kind, string Name, string Id)> _known = [];

    internal static void Start(Dispatcher dispatcher)
    {
        if (_dispatcher is not null) return;
        _dispatcher = dispatcher;
        var generation = Interlocked.Increment(ref _generation);
        _window = CreateWindow();
        _window.AddHook(Hook);
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = Debounce };
        _timer.Tick += (_, _) => { _timer!.Stop(); ScanAsync(generation, announce: true); };
        // What is plugged in now is known, never announced.
        ScanAsync(generation, announce: false);
    }

    /// <summary>
    /// WM_DEVICECHANGE (device nodes changed, volume arrival) is broadcast to top-level windows only: a message-only window never gets it.
    /// So this is a hidden top-level window (a tool window that is never shown, never in the taskbar or Alt+Tab).
    /// </summary>
    internal static System.Windows.Interop.HwndSource CreateWindow() => new(new System.Windows.Interop.HwndSourceParameters("DockhavenUsb")
    {
        WindowStyle = unchecked((int)0x80000000) /* WS_POPUP, not visible */,
        ExtendedWindowStyle = 0x00000080 | 0x08000000 /* WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE */,
        Width = 0, Height = 0
    });

    private static nint Hook(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int WmDeviceChange = 0x0219, Arrival = 0x8000, RemoveComplete = 0x8004, NodesChanged = 0x0007;
        if (message == WmDeviceChange && (int)wParam is Arrival or RemoveComplete or NodesChanged && _timer is { } timer)
        {
            timer.Stop();
            timer.Start();
        }
        return 0;
    }

    /// <summary>Reads the connected USB devices once (off the UI thread) and announces what is new since the last read.</summary>
    private static void ScanAsync(int generation, bool announce) => _ = BackgroundPower.Run(() =>
    {
        var now = new Dictionary<string, (UsbKind Kind, string Name, string Id)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            Collect(now, "SELECT * FROM Win32_DiskDrive WHERE InterfaceType = 'USB' OR MediaType = 'Removable Media' OR MediaType = 'External hard disk media'");
            Collect(now, "SELECT * FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB%' AND (PNPClass = 'WPD' OR PNPClass = 'MEDIA')");
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            AppLog.Write($"USB device scan: {ex.Message}");
            return;
        }
        var arrivals = new List<UsbArrival>();
        var removed = new List<string>();
        lock (Watchers)
        {
            if (generation != _generation) return;
            if (announce)
            {
                foreach (var (key, device) in now.Where(pair => !_known.ContainsKey(pair.Key)))
                    arrivals.Add(new UsbArrival(device.Kind, device.Name, device.Id, UsbStorage.DeviceContainer(device.Id)));
                removed.AddRange(_known.Where(pair => pair.Value.Kind == UsbKind.Storage && !now.ContainsKey(pair.Key)).Select(pair => pair.Value.Id));
            }
            _known = now;
        }
        if (arrivals.Count == 0 && removed.Count == 0) return;
        _dispatcher?.BeginInvoke(() =>
        {
            if (generation != _generation) return;
            foreach (var id in removed)
            {
                var stamp = DateTime.UtcNow;
                var key = DedupeKey(UsbKind.Storage, id);
                IsRepeat(Recent, key, stamp, ArrivalWindow);
                // A disconnect shortens the suppression window for a fresh plug-in.
                Recent[key] = stamp - (ArrivalWindow - ReconnectWindow);
                StorageRemoved?.Invoke(id);
            }
            foreach (var arrival in arrivals)
                if (!IsRepeat(Recent, DedupeKey(arrival.Kind, arrival.PnpId, arrival.Container), DateTime.UtcNow, ArrivalWindow))
                    Arrived?.Invoke(arrival);
        });
    });

    private static void Collect(Dictionary<string, (UsbKind Kind, string Name, string Id)> into, string query)
    {
        using var searcher = new ManagementObjectSearcher(query);
        using var results = searcher.Get();
        foreach (ManagementBaseObject device in results)
        {
            using (device)
            {
                var kind = Classify(Read(device, "InterfaceType"), Read(device, "PNPClass"), Read(device, "MediaType"));
                var id = Read(device, "PNPDeviceID") ?? Read(device, "DeviceID") ?? "";
                if (kind == UsbKind.None || id.Length == 0) continue;
                into[id] = (kind, DeviceName(Read(device, "Caption"), Read(device, "Name")), id);
            }
        }
    }

    private static string? Read(ManagementBaseObject device, string property)
    {
        try { return device.Properties[property]?.Value as string; }
        catch (ManagementException) { return null; }
    }

    internal static string DeviceName(string? caption, string? name) =>
        !string.IsNullOrWhiteSpace(caption) ? caption.Trim() : name?.Trim() ?? "";

    /// <summary>Groups interfaces by Windows' physical-device container when available (a phone's WPD and audio interfaces are one plug-in).</summary>
    internal static string DedupeKey(UsbKind kind, string pnpId, Guid? container = null) =>
        kind != UsbKind.Storage && container is { } id && id != Guid.Empty ? $"usb:{id:N}" : pnpId;

    /// <summary>One plug-in gives one card: the same device key, or interfaces / card-reader slots sharing a physical container.</summary>
    internal static bool IsSameDevice(UsbArrival shown, UsbArrival arrival) =>
        string.Equals(DedupeKey(shown.Kind, shown.PnpId, shown.Container),
            DedupeKey(arrival.Kind, arrival.PnpId, arrival.Container), StringComparison.OrdinalIgnoreCase) ||
        (shown.Container is { } a && a != Guid.Empty && arrival.Container == a);

    internal static void Stop()
    {
        _dispatcher = null;
        Interlocked.Increment(ref _generation);
        Recent.Clear();
        _timer?.Stop();
        _timer = null;
        _window?.Dispose();
        _window = null;
        lock (Watchers) _known = [];
    }
}
