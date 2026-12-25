using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>
/// Shell_NotifyIconGetRect as it arrives at the taskbar window: WM_COPYDATA with dwData 3 and 40 bytes (magic number,
/// message, a size field, padding, window, id, GUID), the same from 32 and 64 bit callers. shell32 asks twice, message
/// 2 for the size and message 1 for the top-left corner, each answered as two 16 bit words. A size of 0 makes the
/// call fail, but a corner of 0 is the point (0,0): answer both or neither. Microsoft does not document any of this.
/// </summary>
internal static class TrayIconRect
{
    private const int Length = 40, Magic = 0x34753423;
    private const uint Corner = 1, Size = 2;

    internal readonly record struct Request(uint Message, nint Window, uint Id, Guid? Guid);

    /// <summary>The question in the block, or null when it is not one this can answer.</summary>
    internal static Request? Read(nint data, int size)
    {
        if (data == 0 || size < Length || Marshal.ReadInt32(data) != Magic) return null;
        var message = (uint)Marshal.ReadInt32(data, 4);
        if (message is not (Corner or Size)) return null;
        var bytes = new byte[16];
        Marshal.Copy(data + 24, bytes, 0, 16);
        var guid = new Guid(bytes);
        // The window handle is cut to 32 bits, as in the icon messages.
        return new(message, (nint)(uint)Marshal.ReadInt32(data, 16), (uint)Marshal.ReadInt32(data, 20), guid == System.Guid.Empty ? null : guid);
    }

    /// <summary>A box of 22 px (at 100% scaling) around the last click: its size or its top-left corner.</summary>
    internal static nint Answer(uint message, int clickX, int clickY, uint dpi)
    {
        var side = (int)(22 * dpi + 48) / 96;
        var (low, high) = message == Size ? (side, side) : (clickX - side / 2, clickY - side / 2);
        return (high << 16) | (low & 0xFFFF);
    }
}
