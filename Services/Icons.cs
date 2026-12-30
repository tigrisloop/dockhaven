using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dockhaven.Services;

internal static class Icons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    internal static ImageSource? Get(string target, int pixels = 128)
    {
        if (MacIconPack.Find(target, pixels) is { } pack) return pack;
        var cacheKey = target + "|" + pixels;
        if (Cache.TryGetValue(cacheKey, out var stored)) return stored;
        if (Cache.Count >= 128) Cache.Clear();
        ImageSource? source = InstalledApp.IsShellTarget(target) ? ApplicationIconProvider.GetForFile(target) : BrandIcons.ForProgram(target);
        if (Path.IsPathFullyQualified(target) && File.Exists(target))
            source = ShellHelper.Shared.Send(ShellHelper.Op.FileIcon, target) ?? source;
        source = MacIconPack.Masked(target, source as BitmapSource) ?? source;
        Cache[cacheKey] = source;
        return source;
    }

}
