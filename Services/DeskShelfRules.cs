using System.IO;
using Dockhaven.Files;

namespace Dockhaven.Services;

/// <summary>One file or folder of a folder view. An online-only one gets an icon by its name, so that nothing fetches it.</summary>
internal sealed record ShelfEntry(string Path, string Name, bool Folder, bool OnlineOnly);

/// <summary>What a folder view shows: the entries, how many more the folder holds, and whether it could be read at all.</summary>
internal sealed record ShelfFolder(IReadOnlyList<ShelfEntry> Entries, int More, bool Missing);

/// <summary>
/// What a desktop shelf shows and what a drop on it means. Nothing here moves, renames or deletes a file: a rule only chooses
/// what is shown.
/// </summary>
internal static class DeskShelfRules
{
    internal const int MaxShown = 200, MaxExtensions = 50;

    /// <summary>A rule as typed ("PDF", "*.pdf", ".pdf") as the list of extensions it means.</summary>
    internal static List<string> Extensions(IEnumerable<string?>? typed) => (typed ?? [])
        .Select(text => (text ?? "").Trim().TrimStart('*').Trim('.').ToLowerInvariant())
        .Where(text => text.Length is > 0 and <= 20 && text.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
        .Select(text => "." + text).Distinct().Take(MaxExtensions).ToList();

    /// <summary>Whether a rule shows this name. No rule shows everything; a rule by extension shows no folders.</summary>
    internal static bool Shows(IReadOnlyCollection<string> extensions, string name, bool folder) =>
        extensions.Count == 0 || !folder && extensions.Any(extension => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Reads a folder view: folders first, then the newest, at most <see cref="MaxShown"/>. Hidden and system files stay out.
    /// Names, times and attributes come with the listing, so no file is opened and an online-only one is not fetched.
    /// Call it off the window thread: the folder may hold thousands of files.
    /// </summary>
    internal static ShelfFolder Read(string folder, IReadOnlyCollection<string> extensions)
    {
        var missing = new ShelfFolder([], 0, true);
        // Never a network path: asking for one contacts that server.
        if (!ShortcutPolicy.IsLocalFullPath(folder)) return missing;
        try
        {
            var options = new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, IgnoreInaccessible = false };
            var all = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options)
                .Where(info => Shows(extensions, info.Name, info is DirectoryInfo))
                .OrderByDescending(info => info is DirectoryInfo).ThenByDescending(info => info.LastWriteTimeUtc)
                .ThenBy(info => info.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var shown = all.Take(MaxShown)
                .Select(info => new ShelfEntry(info.FullName, info.Name, info is DirectoryInfo, IsOnlineOnly(info.Attributes))).ToList();
            return new ShelfFolder(shown, all.Count - shown.Count, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return missing;
        }
    }

    /// <summary>
    /// Whether the icon of a link must come from its name alone, because reading the file would download it. A file that cannot
    /// be asked counts as such. Only for local paths.
    /// </summary>
    internal static bool OnlineOnly(string path)
    {
        try { return IsOnlineOnly(File.GetAttributes(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return true; }
    }

    private static bool IsOnlineOnly(FileAttributes attributes) => (attributes & FilePreviewWindow.OnlineOnly) != 0;
}
