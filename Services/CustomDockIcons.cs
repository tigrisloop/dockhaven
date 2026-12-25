using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

internal static class CustomDockIcons
{
    public static string? PathFor(IReadOnlyDictionary<string, string>? icons, string target) =>
        icons?.FirstOrDefault(item => StringComparer.OrdinalIgnoreCase.Equals(item.Key, target)).Value;

    public static BitmapSource? Find(IReadOnlyDictionary<string, string>? icons, string target, int pixels) =>
        PathFor(icons, target) is { } path ? Read(path, pixels) : null;

    /// <summary>The picture, <paramref name="pixels"/> wide, or null when the file cannot be shown.</summary>
    public static BitmapSource? Read(string path, int pixels = 128) => Load(path, pixels, out _);

    /// <summary>Null when the file can be used as an icon, else the key of the text that says why not.</summary>
    public static string? Problem(string path) =>
        Load(path, 128, out var noPicture) is not null ? null : noPicture ? "IconsIcnsNoPng" : "InvalidDockIcon";

    private static BitmapSource? Load(string path, int pixels, out bool noPicture)
    {
        noPicture = false;
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path)) return null;
        try
        {
            using Stream file = File.OpenRead(path);
            if (!path.EndsWith(".icns", StringComparison.OrdinalIgnoreCase)) return Decode(file, pixels);
            foreach (var png in IcnsFile.Pictures(file, pixels, out noPicture))
            {
                try
                {
                    using var picture = new MemoryStream(png);
                    return Decode(picture, pixels);
                }
                catch (Exception ex) when (Unreadable(ex)) { } // damaged: the next best one
            }
            return null;
        }
        catch (Exception ex) when (Unreadable(ex)) { return null; }
    }

    /// <summary>The dock reads these while it starts: whatever a damaged picture makes the decoder throw, the dock goes on without it.</summary>
    private static bool Unreadable(Exception ex) => ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException
        or ArgumentException or InvalidOperationException or ArithmeticException or ExternalException or OutOfMemoryException;

    private static BitmapSource Decode(Stream stream, int pixels)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = stream;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = pixels;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
