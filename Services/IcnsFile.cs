using System.Buffers.Binary;
using System.IO;

namespace Dockhaven.Services;

/// <summary>
/// The macOS icon file: "icns", the big-endian length of the file, then blocks of a 4-letter type, a big-endian length (header
/// included) and data. Only the square PNG blocks are used (Windows cannot decode JPEG 2000, and the old raw blocks are not read).
/// The file is untrusted: every length is checked, and a picture's size is read before anything decodes it.
/// </summary>
internal static class IcnsFile
{
    internal const int MaxBytes = 10 * 1024 * 1024, MaxBlocks = 256, MaxPictureSize = 1024;

    /// <summary>
    /// The PNG pictures, best first: the smallest that is at least <paramref name="pixels"/> wide, the larger ones, then the smaller
    /// ones from the largest down. None when the file cannot be used; <paramref name="noPicture"/> says that it is sound but holds no PNG.
    /// </summary>
    internal static IEnumerable<byte[]> Pictures(Stream file, int pixels, out bool noPicture)
    {
        noPicture = false;
        if (file.Length is < 8 or > MaxBytes) return [];
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        if (!bytes.AsSpan().StartsWith("icns"u8)) return [];
        var end = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(4));
        if (end < 8 || end > bytes.Length) return [];

        var found = new List<(int Size, Range Data)>();
        for (int at = 8, blocks = 0; at < end; blocks++)
        {
            if (blocks == MaxBlocks || end - at < 8) return [];
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at + 4));
            if (length < 8 || length > end - at) return [];
            var size = PngSize(bytes.AsSpan(at + 8, (int)length - 8));
            if (size > 0) found.Add((size, (at + 8)..(at + (int)length)));
            at += (int)length;
        }
        noPicture = found.Count == 0;
        return found.OrderBy(p => p.Size < pixels).ThenBy(p => p.Size < pixels ? -p.Size : p.Size).Select(p => bytes[p.Data]);
    }

    /// <summary>The width of a square PNG of a sensible size, else 0.</summary>
    private static int PngSize(ReadOnlySpan<byte> data)
    {
        // Signature, then the IHDR chunk: its length, its name, width, height.
        if (data.Length < 24 || !data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) || !data[12..16].SequenceEqual("IHDR"u8)) return 0;
        var width = BinaryPrimitives.ReadUInt32BigEndian(data[16..]);
        return width is > 0 and <= MaxPictureSize && width == BinaryPrimitives.ReadUInt32BigEndian(data[20..]) ? (int)width : 0;
    }
}
