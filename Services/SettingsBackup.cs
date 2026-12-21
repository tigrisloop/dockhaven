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
        byte[]? featureSettings = null;
        var featurePath = Path.Combine(directory, "feature-settings.json");
        if (File.Exists(featurePath))
        {
            using var featureSource = new FileStream(featurePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            featureSettings = WithoutPrivate(featureSource);
        }
        var count = 0;
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var name in Files)
        {
            var path = Path.Combine(directory, name);
            if (name == "feature-settings.json")
            {
                if (featureSettings is null) continue;
                using var featureTarget = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                featureTarget.Write(featureSettings);
                count++;
                continue;
            }
            if (!File.Exists(path)) continue;
            // The files can be open in the dock at this moment; reading with sharing avoids a lock error.
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var target = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            source.CopyTo(target);
            count++;
        }
        return count;
    }

    /// <summary>The note text, the private calendar link and the recordings folder (a path with the user name) stay on this PC: a backup is often shared.</summary>
    private static byte[] WithoutPrivate(Stream source)
    {
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(source) is not System.Text.Json.Nodes.JsonObject root)
                throw new InvalidDataException("Feature settings are not a JSON object.");
            Scrub(root);
            return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (JsonException ex) { throw new InvalidDataException("Feature settings could not be read safely.", ex); }
    }

    private static void Scrub(System.Text.Json.Nodes.JsonNode node)
    {
        if (node is System.Text.Json.Nodes.JsonObject obj)
        {
            foreach (var key in obj.Select(p => p.Key).ToList())
            {
                if (key.Equals("Note", StringComparison.OrdinalIgnoreCase) || key.Equals("CalendarFeedUrl", StringComparison.OrdinalIgnoreCase) || key.Equals("MemoFolder", StringComparison.OrdinalIgnoreCase) || key.Equals("LrclibAppId", StringComparison.OrdinalIgnoreCase)) obj[key] = null;
                else if (obj[key] is { } child) Scrub(child);
            }
        }
        else if (node is System.Text.Json.Nodes.JsonArray array)
            foreach (var child in array.OfType<System.Text.Json.Nodes.JsonNode>()) Scrub(child);
    }

    /// <summary>A file someone else made must not switch on the MCP server (and its "allow" tools) or point Ask AI at another address: those stay as set on this PC.</summary>
    private static byte[] WithoutOutsideAccess(byte[] bytes)
    {
        if (System.Text.Json.Nodes.JsonNode.Parse(bytes) is not System.Text.Json.Nodes.JsonObject root) return bytes;
        foreach (var key in root.Select(p => p.Key).ToList())
            if (key.Equals("Mcp", StringComparison.OrdinalIgnoreCase) || key.Equals("AskAi", StringComparison.OrdinalIgnoreCase)) root.Remove(key);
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

    /// <summary>Restores a backup into <paramref name="directory"/>. The current files are first copied to a "backup-before-restore" folder.</summary>
    public static int Import(string directory, string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        // Check every file is valid JSON before anything is replaced.
        var contents = new Dictionary<string, byte[]>();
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
            using var _ = JsonDocument.Parse(bytes);
            // A backup is shared between people: it must never bring a command line or a script into the dock.
            contents[name] = name == "feature-settings.json" ? KeepLocalLyricsChoices(WithoutOutsideAccess(ShortcutPolicy.Clean(bytes)), directory) : ShortcutPolicy.Clean(bytes);
        }
        if (contents.Count == 0) throw new InvalidDataException("This file holds no Dockhaven settings.");
        var safety = Path.Combine(directory, "backup-before-restore");
        Directory.CreateDirectory(safety);
        foreach (var (name, bytes) in contents)
        {
            var path = Path.Combine(directory, name);
            if (File.Exists(path)) File.Copy(path, Path.Combine(safety, name), overwrite: true);
            // Written beside the target and moved over it, so a crash or full disk never leaves a half-written settings file.
            var temporary = path + ".restore.tmp";
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        return contents.Count;
    }
}
