using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>Saves your dock settings to one zip file and restores them. Only the settings files are included.</summary>
internal static class SettingsBackup
{
    /// <summary>The only files a backup holds (and the only names a restore accepts).</summary>
    internal static readonly string[] Files = ["settings.json", "feature-settings.json", "desktop-widgets.json", "launchpad.json"];

    public static int Export(string directory, string zipPath)
    {
        // Every file is read, checked and scrubbed before the zip is touched: a malformed file never replaces an older backup.
        var prepared = new List<(string Name, byte[] Bytes)>();
        foreach (var name in Files)
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path)) continue;
            // The files can be open in the dock at this moment; reading with sharing avoids a lock error.
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            prepared.Add((name, WithoutPrivate(source, name)));
        }
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (name, bytes) in prepared)
        {
            using var target = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            target.Write(bytes);
        }
        return prepared.Count;
    }

    /// <summary>
    /// A backup is often shared, so what is personal stays on this PC: the note text, the private calendar link, the recordings
    /// folder (a path with the user name), the to-do items, the recent-apps list, the Ramadan dua, tray rules that name a program
    /// path (they carry the user name) and the text of sticky notes on the desktop. Pins and shortcuts stay: they are the dock itself.
    /// </summary>
    private static byte[] WithoutPrivate(Stream source, string fileName)
    {
        try
        {
            using var memory = new MemoryStream();
            source.CopyTo(memory);
            var original = memory.ToArray();
            var node = System.Text.Json.Nodes.JsonNode.Parse(original);
            // The feature settings have always had to be an object. The other files are only checked for valid JSON: a list or a
            // value there is passed on as it is (a list is scrubbed), so an unusual file never stops the whole export.
            if (node is System.Text.Json.Nodes.JsonObject or System.Text.Json.Nodes.JsonArray)
            {
                Scrub(node);
                return System.Text.Encoding.UTF8.GetBytes(node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }
            if (fileName == "feature-settings.json") throw new InvalidDataException(fileName + " is not a JSON object.");
            return original;
        }
        catch (JsonException ex) { throw new InvalidDataException(fileName + " could not be read safely.", ex); }
    }

    /// <summary>Key names whose value is personal text or a personal list in any file of a backup (compared without case).</summary>
    private static readonly string[] PrivateValues = ["Note", "CalendarFeedUrl", "MemoFolder", "LrclibAppId", "Todos", "RamadanDua"];

    private static void Scrub(System.Text.Json.Nodes.JsonNode node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            foreach (var key in obj.Select(p => p.Key).ToList())
            {
                if (PrivateValues.Contains(key, StringComparer.OrdinalIgnoreCase)) obj[key] = null;
                else if (key.Equals("RecentApps", StringComparison.OrdinalIgnoreCase)) obj[key] = new System.Text.Json.Nodes.JsonArray();
                else if (key.Equals("TrayRules", StringComparison.OrdinalIgnoreCase) && obj[key] is System.Text.Json.Nodes.JsonObject rules)
                {
                    foreach (var rule in rules.Select(p => p.Key).Where(k => k.StartsWith("path:", StringComparison.OrdinalIgnoreCase)).ToList()) rules.Remove(rule);
                }
                else if (key.Equals("Options", StringComparison.OrdinalIgnoreCase) && obj[key] is System.Text.Json.Nodes.JsonObject options)
                {
                    // A desktop widget's options: the sticky note keeps its text there.
                    foreach (var option in options.Select(p => p.Key).Where(k => k.Equals("text", StringComparison.OrdinalIgnoreCase)).ToList()) options.Remove(option);
                }
                else if (obj[key] is { } child) Scrub(child);
            }
        }
        else if (node is System.Text.Json.Nodes.JsonArray array)
            foreach (var child in array.OfType<System.Text.Json.Nodes.JsonNode>()) Scrub(child);
    }

    /// <summary>A file someone else made must not switch on the MCP server (and its "allow" tools), point Ask AI at another address, or choose a recordings folder or calendar link: those stay as set on this PC.</summary>
    private static byte[] WithoutOutsideAccess(byte[] bytes)
    {
        if (System.Text.Json.Nodes.JsonNode.Parse(bytes) is not System.Text.Json.Nodes.JsonObject root) return bytes;
        foreach (var key in root.Select(p => p.Key).ToList())
            if (key.Equals("Mcp", StringComparison.OrdinalIgnoreCase) || key.Equals("AskAi", StringComparison.OrdinalIgnoreCase)) root.Remove(key);
        NoNetworkTargets(root);
        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// A backup somebody else made must not switch lyrics on (they send song names to LRCLIB), skip the question about it, or set the
    /// LRCLIB app id: those three keep the value this PC has (a PC with no settings yet starts with lyrics off and not asked).
    /// </summary>
    internal static byte[] KeepLocalLyricsChoices(byte[] bytes, string directory)
    {
        if (System.Text.Json.Nodes.JsonNode.Parse(bytes) is not System.Text.Json.Nodes.JsonObject root) return bytes;
        bool shown = false, asked = false;
        string? appId = null;
        try
        {
            var localPath = Path.Combine(directory, "feature-settings.json");
            if (File.Exists(localPath) && System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(localPath)) is System.Text.Json.Nodes.JsonObject local)
            {
                // A file that already exists and does not say: lyrics on and asked (how every older version behaved).
                shown = local.FirstOrDefault(p => p.Key.Equals("ShowLyrics", StringComparison.OrdinalIgnoreCase)).Value is not { } s || s.GetValueKind() != JsonValueKind.False;
                asked = local.FirstOrDefault(p => p.Key.Equals("LyricsAsked", StringComparison.OrdinalIgnoreCase)).Value is not { } a || a.GetValueKind() != JsonValueKind.False;
                appId = local.FirstOrDefault(p => p.Key.Equals("LrclibAppId", StringComparison.OrdinalIgnoreCase)).Value?.GetValueKind() == JsonValueKind.String
                    ? local.First(p => p.Key.Equals("LrclibAppId", StringComparison.OrdinalIgnoreCase)).Value!.GetValue<string>() : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { shown = asked = false; appId = null; }
        foreach (var key in root.Select(p => p.Key).Where(k => k.Equals("ShowLyrics", StringComparison.OrdinalIgnoreCase) || k.Equals("LyricsAsked", StringComparison.OrdinalIgnoreCase) || k.Equals("LrclibAppId", StringComparison.OrdinalIgnoreCase)).ToList())
            root.Remove(key);
        root["ShowLyrics"] = shown && asked;
        root["LyricsAsked"] = asked;
        root["LrclibAppId"] = appId ?? "";
        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// A restored file must not point the dock at a place chosen by someone else: the recordings folder (a network share would
    /// receive the microphone audio and see this PC's sign-in hash), an icon on a network share and the calendar link are cleared; this PC's own values stay unset until the person picks them.
    /// </summary>
    private static void NoNetworkTargets(System.Text.Json.Nodes.JsonNode node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            foreach (var key in obj.Select(p => p.Key).ToList())
            {
                if (key.Equals("MemoFolder", StringComparison.OrdinalIgnoreCase) || key.Equals("CalendarFeedUrl", StringComparison.OrdinalIgnoreCase)) obj[key] = null;
                else if (key.Equals("CustomIcons", StringComparison.OrdinalIgnoreCase) && obj[key] is System.Text.Json.Nodes.JsonObject icons)
                {
                    foreach (var icon in icons.Where(p => p.Value?.ToString().TrimStart() is ['\\' or '/', ..]).Select(p => p.Key).ToList()) icons.Remove(icon);
                }
                else if (obj[key] is { } child) NoNetworkTargets(child);
            }
        }
        else if (node is System.Text.Json.Nodes.JsonArray array)
            foreach (var child in array.OfType<System.Text.Json.Nodes.JsonNode>()) NoNetworkTargets(child);
    }

    /// <summary>Restores a backup into <paramref name="directory"/>; see <see cref="Restore"/>.</summary>
    public static int Import(string directory, string zipPath) => Restore(directory, Read(zipPath)).Count;

    /// <summary>Restores a backup and restarts the dock. When the restart is refused the restore is undone: the dock stays open and saves as before.</summary>
    internal static bool ImportAndRestart(string directory, string zipPath, Func<bool> restart)
    {
        var attempt = Restore(directory, Read(zipPath));
        if (restart()) return true;
        attempt.Undo();
        return false;
    }

    /// <summary>The settings files of a backup zip, by name, as they are in it.</summary>
    private static Dictionary<string, byte[]> Read(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var files = new Dictionary<string, byte[]>();
        foreach (var name in Files)
        {
            var entry = zip.GetEntry(name);
            if (entry is null) continue;
            if (zip.Entries.Count(item => item.FullName == name) != 1)
                throw new InvalidDataException("A settings file occurs more than once.");
            if (entry.Length > 8 * 1024 * 1024) throw new InvalidDataException("A settings file is too large.");
            using var stream = entry.Open();
            var bytes = new byte[(int)entry.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("A settings file exceeds its declared size.");
            files[name] = bytes;
        }
        return files;
    }

    /// <summary>
    /// The restore itself, for a set of files of a backup by name (other names are ignored). Each one is checked and cleaned before
    /// anything is replaced; then all are replaced or none (<see cref="RestoreAttempt"/>), and nothing saves over them.
    /// </summary>
    internal static RestoreAttempt Restore(string directory, IReadOnlyDictionary<string, byte[]> files)
    {
        // Check every file is valid JSON before anything is replaced.
        var contents = new List<(string Name, byte[] Bytes)>();
        foreach (var name in Files)
        {
            if (!files.TryGetValue(name, out var bytes)) continue;
            using var _ = JsonDocument.Parse(bytes);
            // A backup is shared between people: it must never bring a command line or a script into the dock.
            contents.Add((name, name == "feature-settings.json" ? KeepLocalLyricsChoices(WithoutOutsideAccess(ShortcutPolicy.Clean(bytes)), directory) : ShortcutPolicy.Clean(bytes)));
        }
        if (contents.Count == 0) throw new InvalidDataException("This file holds no Dockhaven settings.");
        return RestoreAttempt.Replace(directory, contents);
    }
}
