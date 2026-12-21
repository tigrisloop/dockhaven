using System.IO;

namespace Dockhaven.Services;

/// <summary>
/// Lyrics from a .lrc file on this PC (the Music folder and the folders in it), tried before anything is sent anywhere. A file
/// counts when its name holds the song's title, and the artist is in the name or in the name of one of its two parent folders.
/// Windows never tells other apps where the playing file is, so a file "next to the song" is found only by this search.
/// </summary>
internal static class LocalLyrics
{
    private const int MaximumFiles = 6000, MaximumBytes = 512 * 1024;
    private static string? _root;

    /// <summary>The folder that is searched (a test points it elsewhere).</summary>
    internal static string Root
    {
        get => _root ?? Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        set => _root = value;
    }

    internal static Lyrics.Line[] Find(string title, string artist)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(Root) || !Directory.Exists(Root)) return [];
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var path in Directory.EnumerateFiles(Root, "*.lrc", options).Take(MaximumFiles))
            {
                var folder = Path.GetDirectoryName(path) ?? "";
                var parents = Path.GetFileName(folder) + " " + Path.GetFileName(Path.GetDirectoryName(folder) ?? "");
                if (!Matches(Path.GetFileNameWithoutExtension(path), parents, title, artist)) continue;
                var info = new FileInfo(path);
                if (info.Length is 0 or > MaximumBytes) continue;
                var lines = Lyrics.Parse(File.ReadAllText(path));
                if (lines.Length > 0) return lines;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Write($"Local lyrics: {ex.Message}");
        }
        return [];
    }

    /// <summary>
    /// The file name (without .lrc) holds the title, and the artist is in the file name or in the folder names (pure, tested).
    /// A file named only after the song is not taken for a known artist: another artist can have a song of the same name.
    /// With no artist known, the title alone decides.
    /// </summary>
    internal static bool Matches(string fileName, string folderName, string title, string artist)
    {
        var name = Lyrics.Normalize(fileName);
        var wanted = Lyrics.Normalize(title);
        if (wanted.Length == 0 || !name.Contains(wanted, StringComparison.Ordinal)) return false;
        var who = Lyrics.Normalize(artist);
        return who.Length == 0 || name.Contains(who, StringComparison.Ordinal) || Lyrics.Normalize(folderName).Contains(who, StringComparison.Ordinal);
    }
}
