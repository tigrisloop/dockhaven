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
    /// <summary>WMI polls intrinsic events by enumerating every matching instance, so a longer interval keeps WmiPrvSE idle.</summary>
    internal const int PollSeconds = 10;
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

    internal static void Start(Dispatcher dispatcher)
    {
        if (_dispatcher is not null) return;
        _dispatcher = dispatcher;
        var generation = Interlocked.Increment(ref _generation);
        // WMI registration can block, so it never runs on the UI thread.
        _ = Task.Run(() =>
        {
            Add(generation, $"SELECT * FROM __InstanceOperationEvent WITHIN {PollSeconds} WHERE TargetInstance ISA 'Win32_DiskDrive' AND (TargetInstance.InterfaceType = 'USB' OR " +
                "TargetInstance.MediaType = 'Removable Media' OR TargetInstance.MediaType = 'External hard disk media')");
            Add(generation, $"SELECT * FROM __InstanceCreationEvent WITHIN {PollSeconds} WHERE TargetInstance ISA 'Win32_PnPEntity' AND TargetInstance.DeviceID LIKE 'USB%' " +
                "AND (TargetInstance.PNPClass = 'WPD' OR TargetInstance.PNPClass = 'MEDIA')");
        });
    }

    private static void Add(int generation, string query)
    {
        ManagementEventWatcher? watcher = null;
        try
        {
            watcher = new ManagementEventWatcher(new WqlEventQuery(query));
            watcher.EventArrived += (_, e) => OnEvent(generation, e);
            watcher.Start();
            // Stop may have run while this registration was in flight.
            bool stopped;
            // Stopped, or stopped and started again, while this registration was in flight: it belongs to an older start.
            lock (Watchers) { stopped = _dispatcher is null || generation != _generation; if (!stopped) Watchers.Add(watcher); }
            if (stopped) watcher.Stop();
            else watcher = null;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            AppLog.Write($"USB device watcher: {ex.Message}");
        }
        finally { watcher?.Dispose(); }
    }

    private static void OnEvent(int generation, EventArrivedEventArgs e)
    {
        try
        {
            using var device = (ManagementBaseObject)e.NewEvent["TargetInstance"];
            // Win32_DiskDrive and Win32_PnPEntity have different properties; a missing one throws, so read each defensively.
            var kind = Classify(Read(device, "InterfaceType"), Read(device, "PNPClass"), Read(device, "MediaType"));
            var id = Read(device, "PNPDeviceID") ?? Read(device, "DeviceID") ?? "";
            if (kind == UsbKind.None || id.Length == 0) return;
            var eventType = e.NewEvent.ClassPath.ClassName;
            var removed = kind == UsbKind.Storage && eventType == "__InstanceDeletionEvent";
            if (!removed && eventType != "__InstanceCreationEvent") return;
            var name = DeviceName(Read(device, "Caption"), Read(device, "Name"));
            // Storage too: the slots of one card reader share a container, so they can be announced once.
            var container = removed ? null : UsbStorage.DeviceContainer(id);
            _dispatcher?.BeginInvoke(() =>
            {
                if (generation != _generation) return;
                if (removed)
                {
                    var now = DateTime.UtcNow;
                    var key = DedupeKey(kind, id);
                    IsRepeat(Recent, key, now, ArrivalWindow);
                    // A disconnect shortens the suppression window for a fresh plug-in.
                    Recent[key] = now - (ArrivalWindow - ReconnectWindow);
                    StorageRemoved?.Invoke(id);
                }
                else if (!IsRepeat(Recent, DedupeKey(kind, id, container), DateTime.UtcNow, ArrivalWindow))
                    Arrived?.Invoke(new UsbArrival(kind, name, id, container));
            });
        }
        catch (Exception ex) when (ex is ManagementException or COMException or InvalidCastException)
        {
            AppLog.Write($"USB device event: {ex.Message}");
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
        List<ManagementEventWatcher> stopping;
        lock (Watchers) { stopping = [.. Watchers]; Watchers.Clear(); }
        _ = Task.Run(() =>
        {
            foreach (var watcher in stopping)
            {
                try { watcher.Stop(); }
                catch (Exception ex) when (ex is ManagementException or COMException) { }
                finally { watcher.Dispose(); }
            }
        });
    }
}
