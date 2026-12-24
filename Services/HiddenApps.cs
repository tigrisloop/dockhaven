using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>App IDs hidden only from Dockhaven All Apps. Folders and other app launchers use their existing data.</summary>
internal sealed class HiddenApps(string path)
{
    private readonly HashSet<string> _ids = Read(path);
    internal bool Contains(string id) => _ids.Contains(id);
    internal bool Any => _ids.Count != 0;
    internal IEnumerable<string> Ids => _ids.Order(StringComparer.OrdinalIgnoreCase);

    internal bool Set(string id, bool hidden)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var next = new HashSet<string>(_ids, StringComparer.OrdinalIgnoreCase);
        if (!(hidden ? next.Add(id) : next.Remove(id))) return true;
        if (RestoredFiles.Keeps(path) || UnreadableFile.Holds(path)) return false;
        var temporary = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(next.Order(StringComparer.OrdinalIgnoreCase)));
            File.Move(temporary, path, overwrite: true);
            if (hidden) _ids.Add(id);
            else _ids.Remove(id);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"Could not save hidden apps: {ex.Message}");
            return false;
        }
    }

    private static HashSet<string> Read(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                if (JsonSerializer.Deserialize<string[]>(File.ReadAllText(path)) is { } ids)
                    return new HashSet<string>(ids.Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.OrdinalIgnoreCase);
                UnreadableFile.Keep(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            UnreadableFile.Keep(path, ex);
        }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }
}
