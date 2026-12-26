using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// How much each app (and each thing opened from Quick Search) is used, to order the app screen, Quick Search and the Start menu.
/// Apps: what Windows itself counts (how often an app was started and how long it was in front, kept for the Start menu) plus the
/// launches Dockhaven counts in app-usage.json. Everything else is only in that file, under a prefix ("action:", "file:",
/// "command:", "workspace:"). What a person opens is private: it stays in that file, never in a backup, a log or a report.
/// With the usage switch off nothing is read or written.
/// </summary>
internal static class AppUsage
{
    /// <summary>How many entries that are not apps the file holds; the least used one makes room for a new one, and the others' counts are halved.</summary>
    internal const int MaxOther = 100;

    private const string UserAssist = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count";
    private static readonly string[] Prefixes = ["action:", "file:", "command:", "workspace:"];

    // Tests put their own in place of these three.
    internal static Func<string> FilePath = () => Path.Combine(Dockhaven.App.DataDirectory, "app-usage.json");
    internal static Func<bool> Enabled = () => (System.Windows.Application.Current as App)?.FeaturePreferences.Current.UsageRanking?.Off != true;
    internal static Func<IEnumerable<(string Id, double Score)>> WindowsCounts = ReadWindows;

    /// <summary>The key of a Quick Search action: a Windows page or tool, a command, a workspace, a plugin row or an own page.</summary>
    internal static string KeyOf(string target) =>
        target.StartsWith(QuickSearchActions.CommandPrefix, StringComparison.Ordinal) ? "command:" + target[QuickSearchActions.CommandPrefix.Length..]
        : Workspaces.IdOf(target) is { } workspace ? "workspace:" + workspace
        : "action:" + target;

    internal static string FileKey(string path) => "file:" + path;

    /// <summary>A score per key: what Windows counts for an app, plus 2 for each open Dockhaven counted.</summary>
    public static Dictionary<string, double> Scores()
    {
        var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (!Enabled()) return scores;
        foreach (var (id, score) in WindowsCounts()) scores[id] = score;
        foreach (var (id, opens) in Own())
            scores[id] = scores.GetValueOrDefault(id) + opens * 2.0;
        return scores;
    }

    /// <summary>Counts one open from Dockhaven.</summary>
    public static void Record(string id)
    {
        if (!Enabled()) return;
        var path = FilePath();
        var own = Own();
        if (UnreadableFile.Holds(path)) return; // asked after the read, which is what finds that out
        own[id] = own.GetValueOrDefault(id) + 1;
        var excess = own.Keys.Count(IsOther) - MaxOther;
        if (excess > 0)
        {
            var others = own.Keys.Where(key => IsOther(key) && !key.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList();
            // A stable sort: among equally used entries the oldest goes first.
            var dropped = others.OrderBy(key => own[key]).Take(excess).ToHashSet();
            // The rest fade, or a full list of old counts would push out everything new.
            foreach (var key in others)
                if (dropped.Contains(key)) own.Remove(key);
                else own[key] = Math.Max(1, own[key] / 2);
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(own));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Forgets what Dockhaven counted, with the copies of a damaged file. Windows keeps its own counts. False when a file could not be removed.</summary>
    public static bool Clear()
    {
        try
        {
            var path = FilePath();
            // The file, a leftover .tmp and the .bad copies: all of them name what was opened.
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*"))
                File.Delete(file);
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool IsOther(string key) => Prefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, int> Own()
    {
        var own = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var path = FilePath();
        try
        {
            if (!File.Exists(path)) return own;
            if (JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path)) is { } saved)
                foreach (var (id, opens) in saved) own[id] = opens;
            else UnreadableFile.Keep(path);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { UnreadableFile.Keep(path, ex); }
        return own;
    }

    /// <summary>Per app: starts (at most 50, so one app started by a shortcut key all day does not crowd out the rest) plus minutes in front / 20.</summary>
    private static IEnumerable<(string Id, double Score)> ReadWindows()
    {
        var scores = new List<(string, double)>();
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(UserAssist);
            foreach (var name in key?.GetValueNames() ?? [])
            {
                if (key!.GetValue(name) is not byte[] { Length: >= 16 } data) continue;
                var starts = BitConverter.ToInt32(data, 4);
                var focusMinutes = BitConverter.ToInt32(data, 12) / 60000.0;
                var score = Math.Min(Math.Max(starts, 0), 50) + Math.Max(focusMinutes, 0) / 20;
                if (score > 0) scores.Add((Rot13(name), score));
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("App usage could not be read: {0}", ex.Message);
        }
        return scores;
    }

    // Windows keeps these names with every letter moved 13 places along the alphabet.
    private static string Rot13(string text) => string.Create(text.Length, text, (span, source) =>
    {
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            span[i] = c is >= 'a' and <= 'z' ? (char)('a' + (c - 'a' + 13) % 26)
                : c is >= 'A' and <= 'Z' ? (char)('A' + (c - 'A' + 13) % 26)
                : c;
        }
    });
}
