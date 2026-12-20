using System.Text.RegularExpressions;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Dockhaven.Services.Widgets;

/// <param name="Kind">"mouse", "keyboard", "headphones" or "other", guessed from the name.</param>
public sealed record DeviceBattery(string Name, int Percent, string Kind);

/// <summary>
/// The battery level Windows keeps for connected Bluetooth devices (mice, keyboards, headphones), the same number the
/// Bluetooth settings page shows. Read on request only: two short device queries, no background work.
/// </summary>
public static partial class BluetoothBatteries
{
    private const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string InstanceKey = "System.Devices.DeviceInstanceId";
    private const string LastConnectedKey = "{2BD67D8B-8BEB-48D5-87E0-6CDA3428040A} 11";

    /// <summary>A Bluetooth mouse drops its link while it sleeps; one used in the last hours still counts.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromHours(12);
    private const string BluetoothClass = "System.Devices.ClassGuid:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\"";

    public static async Task<IReadOnlyList<DeviceBattery>> ReadAsync()
    {
#if DEBUG
        if (Promo.On) return Promo.Batteries;
#endif
        // Windows also keeps the last level of devices paired long ago; only those connected now (or lately) are shown.
        var connected = await ConnectedEndpointsAsync();
        var found = new Dictionary<string, DeviceBattery>(StringComparer.OrdinalIgnoreCase);
        var nodes = await BatteryNodesAsync();
        foreach (var node in nodes)
        {
            if (!node.Properties.TryGetValue(BatteryKey, out var level) || level is not byte percent) continue;
            if (!node.Properties.TryGetValue(InstanceKey, out var instance) || instance is not string id) continue;
            if (AddressOfInstance(id) is not { } address || found.ContainsKey(address)) continue;
            var recent = node.Properties.TryGetValue(LastConnectedKey, out var last) && last is DateTimeOffset when && DateTimeOffset.Now - when < Recent;
            if (!connected.ContainsKey(address) && !recent) continue;
            var name = string.IsNullOrWhiteSpace(node.Name) ? "Bluetooth" : node.Name.Trim();
            found[address] = new DeviceBattery(name, Math.Clamp((int)percent, 0, 100), KindOf(name, id));
        }
        return found.Values.OrderBy(d => d.Kind switch { "mouse" => 0, "keyboard" => 1, "headphones" => 2, _ => 3 }).ThenBy(d => d.Name).ToList();
    }

    internal sealed record Peripheral(string Name, int? Percent);

    internal static async Task<IReadOnlyList<Peripheral>> ReadConnectedAsync()
    {
        var connected = await ConnectedEndpointsAsync();
        if (connected.Count == 0) return [];
        var levels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var node in await BatteryNodesAsync())
            {
                if (node.Properties.TryGetValue(InstanceKey, out var instance) && instance is string id &&
                    AddressOfInstance(id) is { } address &&
                    node.Properties.TryGetValue(BatteryKey, out var value) && value is byte percent && percent <= 100)
                    levels.TryAdd(address, percent);
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write($"Bluetooth peripheral battery levels: {ex.Message}");
        }
        return connected.Select(pair => new Peripheral(pair.Value, levels.TryGetValue(pair.Key, out var percent) ? percent : null))
            .OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal sealed record PairedDevice(string Name, bool Connected, int? Percent, string Kind);

    /// <summary>One device as Windows lists it: classic and low-energy entries of one gadget share an address.</summary>
    internal readonly record struct Listed(string Name, string Address, bool Connected);

    /// <summary>Joins the classic and low-energy entries of one device (same address), connected first, then by name.</summary>
    internal static IReadOnlyList<PairedDevice> Merge(IEnumerable<Listed> listed, IReadOnlyDictionary<string, int> levels)
    {
        var byAddress = new Dictionary<string, Listed>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in listed)
        {
            if (string.IsNullOrWhiteSpace(item.Name) || IsLocalDevice(item.Name.Trim())) continue;
            var key = item.Address.Length > 0 ? item.Address : item.Name.Trim();
            byAddress[key] = byAddress.TryGetValue(key, out var known)
                ? known with { Connected = known.Connected || item.Connected }
                : item with { Name = item.Name.Trim() };
        }
        return byAddress.Select(pair => new PairedDevice(pair.Value.Name, pair.Value.Connected,
                levels.TryGetValue(pair.Key, out var percent) ? percent : null, KindOf(pair.Value.Name, "")))
            .OrderByDescending(device => device.Connected).ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private const string ProtocolFilter = "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\")";
    private const string AepConnected = "System.Devices.Aep.IsConnected", AepAddress = "System.Devices.Aep.DeviceAddress";

    /// <summary>Every device paired with this PC, connected or not, with the battery level Windows knows. Read on request only.</summary>
    internal static async Task<IReadOnlyList<PairedDevice>> ReadPairedAsync()
    {
        var listed = new List<Listed>();
        foreach (var device in await DeviceInformation.FindAllAsync(ProtocolFilter + " AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True",
                     [AepConnected, AepAddress], DeviceInformationKind.AssociationEndpoint))
        {
            var address = device.Properties.TryGetValue(AepAddress, out var a) && a is string text ? text.Replace(":", "").ToUpperInvariant() : "";
            listed.Add(new Listed(device.Name ?? "", address, device.Properties.TryGetValue(AepConnected, out var c) && c is true));
        }
        var levels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var node in await BatteryNodesAsync())
                if (node.Properties.TryGetValue(InstanceKey, out var instance) && instance is string id && AddressOfInstance(id) is { } address &&
                    node.Properties.TryGetValue(BatteryKey, out var value) && value is byte percent && percent <= 100)
                    levels.TryAdd(address, percent);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write($"Bluetooth battery levels: {ex.Message}");
        }
        return Merge(listed, levels);
    }

    internal sealed record Nearby(string Id, string Name);

    /// <summary>Looks for devices that are not paired yet for <paramref name="duration"/> (Windows scans only while a watcher runs).</summary>
    internal static async Task<IReadOnlyList<Nearby>> SearchNearbyAsync(TimeSpan duration, CancellationToken cancel)
    {
        var found = new Dictionary<string, Nearby>(StringComparer.OrdinalIgnoreCase);
        var watcher = DeviceInformation.CreateWatcher(ProtocolFilter + " AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#False",
            [AepAddress], DeviceInformationKind.AssociationEndpoint);
        watcher.Added += (_, device) =>
        {
            if (string.IsNullOrWhiteSpace(device.Name)) return; // unnamed advertisements are not something to pair by hand
            var key = device.Properties.TryGetValue(AepAddress, out var a) && a is string text ? text.Replace(":", "").ToUpperInvariant() : device.Id;
            lock (found) found.TryAdd(key, new Nearby(device.Id, device.Name.Trim()));
        };
        watcher.Start();
        try { await Task.Delay(duration, cancel); }
        catch (OperationCanceledException) { }
        finally
        {
            try
            {
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop();
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        }
        lock (found) return found.Values.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).Take(12).ToArray();
    }

    /// <summary>Pairs with a device found by <see cref="SearchNearbyAsync"/>; false when Windows could not (it may need its own settings page).</summary>
    internal static async Task<bool> PairAsync(string id)
    {
        try
        {
            var info = await DeviceInformation.CreateFromIdAsync(id, [], DeviceInformationKind.AssociationEndpoint);
            if (!info.Pairing.CanPair) return info.Pairing.IsPaired;
            var result = await info.Pairing.PairAsync();
            return result.Status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Write($"Bluetooth pairing: {ex.Message}");
            return false;
        }
    }

    internal static bool IsLocalDevice(string name) =>
        name.Equals("This PC", StringComparison.OrdinalIgnoreCase) ||
        name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    private static async Task<Dictionary<string, string>> ConnectedEndpointsAsync()
    {
        var connected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var selector in new[]
                 {
                     BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
                     BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)
                 })
        {
            foreach (var device in await DeviceInformation.FindAllAsync(selector))
            {
                if (string.IsNullOrWhiteSpace(device.Name)) continue;
                var name = device.Name.Trim();
                if (IsLocalDevice(name)) continue;
                connected.TryAdd(AddressOfId(device.Id) ?? device.Id, name);
            }
        }
        return connected;
    }

    private static Windows.Foundation.IAsyncOperation<DeviceInformationCollection> BatteryNodesAsync() =>
        DeviceInformation.FindAllAsync(BluetoothClass, [BatteryKey, InstanceKey, LastConnectedKey], DeviceInformationKind.Device);

    /// <summary>"BluetoothLE#BluetoothLE00:11:…-ed:de:c1:01:98:3d" → "EDDEC101983D".</summary>
    private static string? AddressOfId(string id)
    {
        var dash = id.LastIndexOf('-');
        if (dash < 0) return null;
        var address = id[(dash + 1)..].Replace(":", "");
        return address.Length == 12 ? address.ToUpperInvariant() : null;
    }

    /// <summary>"BTHLE\DEV_EDDEC101983D\…" or "BTHENUM\{…}_…\7&amp;…&amp;0&amp;E65D27240913_C00000000" → the address.</summary>
    private static string? AddressOfInstance(string instance) =>
        AddressPattern().Match(instance) is { Success: true } match ? match.Groups[1].Value.ToUpperInvariant() : null;

    [GeneratedRegex(@"(?:DEV_|&)([0-9A-Fa-f]{12})(?:\\|_|$)")]
    private static partial Regex AddressPattern();

    internal static string KindOf(string name, string instance)
    {
        var lower = name.ToLowerInvariant();
        if (lower.Contains("mouse") || lower.Contains("fare") || lower.Contains("mx master") || lower.Contains("mx anywhere")) return "mouse";
        if (lower.Contains("key") || lower.Contains("klavye")) return "keyboard";
        if (lower.Contains("bud") || lower.Contains("pod") || lower.Contains("phone") || lower.Contains("kulaklık") || lower.Contains("headset")
            || lower.Contains("wh-") || lower.Contains("wf-") || lower.Contains("jbl") || lower.Contains("beats")) return "headphones";
        // Classic Bluetooth devices that report a level are almost always headsets (the hands-free profile carries it).
        return instance.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase) ? "headphones" : "other";
    }
}
