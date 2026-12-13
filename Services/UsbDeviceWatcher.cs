using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Dockhaven.Services;

public enum UsbKind { None, Storage, Phone, Audio }

/// <summary>A USB device that just arrived. <paramref name="PnpId"/> identifies the physical disk for storage devices.</summary>
internal sealed record UsbArrival(UsbKind Kind, string Name, string PnpId);

/// <summary>Announces new USB drives, phones and headsets. Devices already connected at startup are never announced.</summary>
internal static class UsbDeviceWatcher
{
    private static readonly List<ManagementEventWatcher> Watchers = [];
    private static readonly Dictionary<string, DateTime> Recent = [];
    private static Dispatcher? _dispatcher;
    private static int _generation;

    /// <summary>Raised on the UI thread once per arriving device.</summary>
    internal static event Action<UsbArrival>? Arrived;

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
            Add(generation, "SELECT * FROM __InstanceCreationEvent WITHIN 5 WHERE TargetInstance ISA 'Win32_DiskDrive' AND (TargetInstance.InterfaceType = 'USB' OR " +
                "TargetInstance.MediaType = 'Removable Media' OR TargetInstance.MediaType = 'External hard disk media')");
            Add(generation, "SELECT * FROM __InstanceCreationEvent WITHIN 5 WHERE TargetInstance ISA 'Win32_PnPEntity' AND TargetInstance.DeviceID LIKE 'USB%' " +
                "AND (TargetInstance.PNPClass = 'WPD' OR TargetInstance.PNPClass = 'MEDIA')");
        });
    }

    private static void Add(int generation, string query)
    {
        try
        {
            var watcher = new ManagementEventWatcher(new WqlEventQuery(query));
            watcher.EventArrived += OnEvent;
            watcher.Start();
            // Stop may have run while this registration was in flight.
            bool stopped;
            // Stopped, or stopped and started again, while this registration was in flight: it belongs to an older start.
            lock (Watchers) { stopped = _dispatcher is null || generation != _generation; if (!stopped) Watchers.Add(watcher); }
            if (stopped) { watcher.Stop(); watcher.Dispose(); }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            AppLog.Write($"USB device watcher: {ex.Message}");
        }
    }

    private static void OnEvent(object sender, EventArrivedEventArgs e)
    {
        try
        {
            using var device = (ManagementBaseObject)e.NewEvent["TargetInstance"];
            // Win32_DiskDrive and Win32_PnPEntity have different properties; a missing one throws, so read each defensively.
            var kind = Classify(Read(device, "InterfaceType"), Read(device, "PNPClass"), Read(device, "MediaType"));
            var id = Read(device, "PNPDeviceID") ?? Read(device, "DeviceID") ?? "";
            if (kind == UsbKind.None || id.Length == 0) return;
            var name = Read(device, "Caption") ?? Read(device, "Name") ?? "USB";
            // The interfaces of one phone or headset arrive together; two separate devices of one model rarely arrive within 2 seconds.
            var window = kind == UsbKind.Storage ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(2);
            lock (Recent) { if (IsRepeat(Recent, DedupeKey(kind, id), DateTime.UtcNow, window)) return; }
            _dispatcher?.BeginInvoke(() => Arrived?.Invoke(new UsbArrival(kind, name, id)));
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

    /// <summary>One headset or phone makes several PnP entries (one per interface); they share the vendor and product id.</summary>
    internal static string DedupeKey(UsbKind kind, string pnpId)
    {
        if (kind == UsbKind.Storage) return pnpId;
        var match = System.Text.RegularExpressions.Regex.Match(pnpId, @"VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success ? kind + ":" + match.Value.ToUpperInvariant() : pnpId;
    }

    internal static void Stop()
    {
        _dispatcher = null;
        Interlocked.Increment(ref _generation);
        List<ManagementEventWatcher> stopping;
        lock (Watchers) { stopping = [.. Watchers]; Watchers.Clear(); }
        _ = Task.Run(() =>
        {
            foreach (var watcher in stopping)
            {
                try { watcher.Stop(); watcher.Dispose(); }
                catch (Exception ex) when (ex is ManagementException or COMException) { }
            }
        });
    }
}
