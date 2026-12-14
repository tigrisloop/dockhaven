using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>A connected display, with the key it is remembered by (see <see cref="WallpaperDisplayKey"/>).</summary>
internal sealed record ConnectedDisplay(string? Key, string Name, Int32Rect Bounds, bool Primary, nint Handle);

/// <summary>
/// Asks Windows which monitor is behind each display: the monitor device path and EDID from QueryDisplayConfig,
/// the device interface name from EnumDisplayDevices when that fails, and the serial number from the monitor's EDID
/// in the registry. Anything Windows will not tell is left out; nothing here is fatal.
/// </summary>
internal static class DisplayIdentity
{
    internal static IReadOnlyList<ConnectedDisplay> Connected()
    {
        var displays = Displays.Read();
        var byGdi = Targets();
        var result = new List<ConnectedDisplay>();
        foreach (var display in displays)
        {
            if (!Displays.TryGetAreas(display.Handle, out var bounds, out _)) continue;
            byGdi.TryGetValue(display.Id, out var target);
            var path = target.Path;
            if (string.IsNullOrWhiteSpace(path)) path = display.InterfaceId ?? "";
            EdidInfo? edid = ReadEdid(path);
            edid ??= ReadEdidByMonitor(display.MonitorId); // no device path: find the same registry entry by the monitor's driver
            if (edid is null && target.Manufacturer is { Length: > 0 }) edid = new EdidInfo(target.Manufacturer, target.Product, 0);
            var name = !string.IsNullOrWhiteSpace(target.Name) ? target.Name! : display.Id.TrimStart('\\', '.');
            result.Add(new ConnectedDisplay(WallpaperDisplayKey.Build(path, edid), name, bounds, display.Primary, display.Handle));
        }
        return WithUniqueKeys(result);
    }

    /// <summary>
    /// Two displays that came out with the same key (identical models with no device path, so no serial to tell them apart) cannot be
    /// remembered separately: both are treated as unidentifiable (null key) until Windows gives each a unique identity, instead of
    /// sharing one choice and one window.
    /// </summary>
    internal static IReadOnlyList<ConnectedDisplay> WithUniqueKeys(IReadOnlyList<ConnectedDisplay> displays)
    {
        var duplicated = displays.Where(d => d.Key is not null).GroupBy(d => d.Key!, StringComparer.Ordinal)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        return duplicated.Count == 0 ? displays : displays.Select(d => d.Key is not null && duplicated.Contains(d.Key) ? d with { Key = null } : d).ToList();
    }

    /// <summary>The full desktop across every display, in pixels.</summary>
    internal static Int32Rect Union(IEnumerable<ConnectedDisplay> displays)
    {
        var list = displays.Select(d => d.Bounds).ToList();
        if (list.Count == 0) return Int32Rect.Empty;
        var left = list.Min(b => b.X);
        var top = list.Min(b => b.Y);
        return new Int32Rect(left, top, list.Max(b => b.X + b.Width) - left, list.Max(b => b.Y + b.Height) - top);
    }

    private static EdidInfo? ReadEdid(string devicePath)
    {
        if (WallpaperDisplayKey.EdidRegistryPath(devicePath) is not { } sub) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(sub);
            return WallpaperDisplayKey.ParseEdid(key?.GetValue("EDID") as byte[]);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>Finds the monitor's registry entry by its driver value, for displays Windows gave no device path.</summary>
    private static EdidInfo? ReadEdidByMonitor(string? monitorId)
    {
        if (WallpaperDisplayKey.MonitorDriver(monitorId) is not { } monitor) return null;
        try
        {
            using var hardware = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" + monitor.Hardware);
            foreach (var instance in hardware?.GetSubKeyNames() ?? [])
            {
                using var key = hardware!.OpenSubKey(instance);
                if (!string.Equals(key?.GetValue("Driver") as string, monitor.Driver, StringComparison.OrdinalIgnoreCase)) continue;
                using var parameters = key!.OpenSubKey("Device Parameters");
                return WallpaperDisplayKey.ParseEdid(parameters?.GetValue("EDID") as byte[]);
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
        }
        return null;
    }

    private readonly record struct Target(string? Path, string? Name, string? Manufacturer, int Product);

    /// <summary>For each GDI display name (\\.\DISPLAY1), what QueryDisplayConfig says about the monitor on it.</summary>
    private static Dictionary<string, Target> Targets()
    {
        var map = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (GetDisplayConfigBufferSizes(2 /* QDC_ONLY_ACTIVE_PATHS */, out var pathCount, out var modeCount) != 0 || pathCount == 0) return map;
            var paths = new byte[pathCount * PathSize];
            var modes = new byte[modeCount * ModeSize];
            if (QueryDisplayConfig(2, ref pathCount, paths, ref modeCount, modes, 0) != 0) return map;
            for (var i = 0; i < pathCount; i++)
            {
                var offset = i * PathSize;
                var source = new SourceName { Header = Header(1, Marshal.SizeOf<SourceName>(), paths, offset, 0) };
                var target = new TargetName { Header = Header(2, Marshal.SizeOf<TargetName>(), paths, offset, 20) };
                if (DisplayConfigGetDeviceInfo(ref source) != 0) continue;
                var found = DisplayConfigGetDeviceInfo(ref target) == 0
                    ? new Target(target.DevicePath, target.FriendlyName, Manufacturer(target.EdidManufacturer), target.EdidProduct)
                    : default;
                if (!string.IsNullOrEmpty(source.GdiName)) map[source.GdiName] = found;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or OverflowException)
        {
            AppLog.Write("Display identity: QueryDisplayConfig is not available (" + ex.Message + ")");
        }
        return map;
    }

    private static string Manufacturer(ushort packed)
    {
        // The EDID manufacturer code arrives byte-swapped: three letters of five bits.
        int value = (packed >> 8) | ((packed & 0xFF) << 8);
        var letters = new[] { (value >> 10) & 0x1F, (value >> 5) & 0x1F, value & 0x1F };
        return letters.All(l => l is >= 1 and <= 26) ? new string(letters.Select(l => (char)('A' + l - 1)).ToArray()) : "";
    }

    private const int PathSize = 72, ModeSize = 64;

    private static DeviceInfoHeader Header(int type, int size, byte[] paths, int offset, int adapterOffset) => new()
    {
        Type = type, Size = size,
        AdapterLow = BitConverter.ToUInt32(paths, offset + adapterOffset),
        AdapterHigh = BitConverter.ToInt32(paths, offset + adapterOffset + 4),
        Id = BitConverter.ToUInt32(paths, offset + adapterOffset + 8)
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader { public int Type, Size; public uint AdapterLow; public int AdapterHigh; public uint Id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetName
    {
        public DeviceInfoHeader Header;
        public uint Flags, OutputTechnology;
        public ushort EdidManufacturer, EdidProduct;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out int paths, out int modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref int paths, byte[] pathInfo, ref int modes, byte[] modeInfo, nint topology);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] private static extern int DisplayConfigGetDeviceInfo(ref SourceName info);
    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")] private static extern int DisplayConfigGetDeviceInfo(ref TargetName info);
}
