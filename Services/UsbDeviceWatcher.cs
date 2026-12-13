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

    /// <summary>Raised on the UI thread once per arriving device.</summary>
    internal static event Action<UsbArrival>? Arrived;

    internal static UsbKind Classify(string? interfaceType, string? pnpClass)
    {
        if (string.Equals(interfaceType, "USB", StringComparison.OrdinalIgnoreCase)) return UsbKind.Storage;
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
        // WMI registration can block, so it never runs on the UI thread.
        _ = Task.Run(() =>
        {
            Add("SELECT * FROM __InstanceCreationEvent WITHIN 5 WHERE TargetInstance ISA 'Win32_DiskDrive' AND TargetInstance.InterfaceType = 'USB'");
            Add("SELECT * FROM __InstanceCreationEvent WITHIN 5 WHERE TargetInstance ISA 'Win32_PnPEntity' AND TargetInstance.DeviceID LIKE 'USB%' " +
                "AND (TargetInstance.PNPClass = 'WPD' OR TargetInstance.PNPClass = 'MEDIA')");
        });
    }

    private static void Add(string query)
    {
        try
        {
            var watcher = new ManagementEventWatcher(new WqlEventQuery(query));
            watcher.EventArrived += OnEvent;
            watcher.Start();
            lock (Watchers) Watchers.Add(watcher);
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
            var interfaceType = device.Properties["InterfaceType"]?.Value as string;
            string? pnpClass = null;
            try { pnpClass = device.Properties["PNPClass"]?.Value as string; }
            catch (ManagementException) { } // Win32_DiskDrive has no PNPClass
            var kind = Classify(interfaceType, pnpClass);
            var id = (device.Properties["PNPDeviceID"]?.Value ?? device.Properties["DeviceID"]?.Value) as string ?? "";
            if (kind == UsbKind.None || id.Length == 0) return;
            var name = (device.Properties["Caption"]?.Value as string) ?? (device.Properties["Name"]?.Value as string) ?? "USB";
            lock (Recent) { if (IsRepeat(Recent, id, DateTime.UtcNow, TimeSpan.FromSeconds(5))) return; }
            _dispatcher?.BeginInvoke(() => Arrived?.Invoke(new UsbArrival(kind, name, id)));
        }
        catch (Exception ex) when (ex is ManagementException or COMException or InvalidCastException)
        {
            AppLog.Write($"USB device event: {ex.Message}");
        }
    }

    internal static void Stop()
    {
        _dispatcher = null;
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
