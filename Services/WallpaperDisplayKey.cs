namespace Dockhaven.Services;

/// <summary>What the EDID block of a monitor says about it.</summary>
internal readonly record struct EdidInfo(string Manufacturer, int Product, uint Serial);

/// <summary>
/// The name a display is remembered by: its Windows monitor device path, or, when Windows gives no path, the
/// manufacturer, product and serial from its EDID. Never the display's number, which changes when displays are
/// plugged in a different order.
/// </summary>
internal static class WallpaperDisplayKey
{
    /// <summary>The key, or null when nothing identifies the display (then it cannot be remembered).</summary>
    internal static string? Build(string? devicePath, EdidInfo? edid)
    {
        if (!string.IsNullOrWhiteSpace(devicePath))
            return "path:" + devicePath.Trim().ToLowerInvariant();
        if (edid is { Manufacturer.Length: > 0 } info)
            return $"edid:{info.Manufacturer.ToUpperInvariant()}-{info.Product:X4}-{info.Serial:X8}";
        return null;
    }

    /// <summary>
    /// Reads the manufacturer (three letters), product code and serial number from a 128-byte or longer EDID block.
    /// Null when the block is too short or does not start with the EDID header.
    /// </summary>
    internal static EdidInfo? ParseEdid(byte[]? block)
    {
        if (block is not { Length: >= 16 }) return null;
        ReadOnlySpan<byte> header = [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];
        if (!block.AsSpan(0, 8).SequenceEqual(header)) return null;
        int packed = (block[8] << 8) | block[9];
        var letters = new[] { (packed >> 10) & 0x1F, (packed >> 5) & 0x1F, packed & 0x1F };
        if (letters.Any(l => l is < 1 or > 26)) return null;
        var manufacturer = new string(letters.Select(l => (char)('A' + l - 1)).ToArray());
        var product = block[10] | (block[11] << 8);
        var serial = (uint)(block[12] | (block[13] << 8) | (block[14] << 16) | (block[15] << 24));
        return new EdidInfo(manufacturer, product, serial);
    }

    /// <summary>
    /// From a monitor id (<c>MONITOR\GSM5B09\{4d36e96e-e325-11ce-bfc1-08002be10318}\0001</c>) the hardware name (<c>GSM5B09</c>) and the
    /// driver value (<c>{guid}\0001</c>) that its registry instance carries; null when the id is not of that shape.
    /// </summary>
    internal static (string Hardware, string Driver)? MonitorDriver(string? monitorId)
    {
        var parts = (monitorId ?? "").Split('\\');
        if (parts.Length != 4 || !parts[0].Equals("MONITOR", StringComparison.OrdinalIgnoreCase) || parts.Any(p => p.Length == 0)) return null;
        return (parts[1], parts[2] + "\\" + parts[3]);
    }

    /// <summary>The registry place of a monitor's EDID, from its device path (<c>\\?\DISPLAY#GSM5B09#5&amp;abc&amp;0&amp;UID4352#{guid}</c>).</summary>
    internal static string? EdidRegistryPath(string? devicePath)
    {
        var parts = (devicePath ?? "").Split('#');
        if (parts.Length < 3 || parts[0].Length == 0 || parts[1].Length == 0 || parts[2].Length == 0) return null;
        return $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters";
    }
}
