using System.IO;
using System.Text.Json.Nodes;

namespace Dockhaven.Services;

/// <summary>
/// What a dock shortcut or pin may point to. A restored backup (which people share) or a hand-edited settings file must not
/// be able to start a script, a network (UNC) program or an arbitrary command line from the dock.
/// </summary>
internal static class ShortcutPolicy
{
    private static readonly HashSet<string> Scripts = new(StringComparer.OrdinalIgnoreCase)
    { ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".msi", ".msp", ".reg", ".scr", ".pif", ".com", ".cpl", ".jar", ".sct", ".wsc", ".xll", ".application", ".appref-ms", ".msix", ".appx" };

    internal static bool Allowed(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return false;
        if (QuickSearchActions.IsKnownTarget(target)) return true;
        if (Groups.IsGroupTarget(target)) return true;   // a dock group: only an id, its apps are checked separately
        if (DockLayoutKit.IsLayoutItem(target)) return true;   // a spacer or separator: nothing to launch
        if (Workspaces.IsWorkspaceTarget(target)) return true;   // a workspace: only an id, its programs are checked when it opens
        if (InstalledApp.IsShellTarget(target)) return true;
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") return true;
        if (!IsLocalFullPath(target)) return false;
        // Windows ignores trailing dots and spaces and runs "file::$DATA" as the file, so judge the name as Windows would.
        if (target.IndexOf(':', 2) >= 0) return false;
        return !Scripts.Contains(Path.GetExtension(target.TrimEnd(' ', '.')));
    }

    /// <summary>
    /// A network or device path: two directory separators of either kind at the start (\\host\share, //host/share, \/host, and the
    /// \\?\ and \\.\ forms). .NET on Windows treats "/" like "\", so a check for a leading "\\" alone misses "//host/share".
    /// Probing or writing such a path contacts that host, so a path that came from a settings file must not be one.
    /// </summary>
    internal static bool IsNetworkPath(string? path) =>
        path is { Length: >= 2 } && (path[0] is '\\' or '/') && (path[1] is '\\' or '/');

    /// <summary>A full path on a local drive: absolute, not relative to the current folder or drive, and not a network or device path.</summary>
    internal static bool IsLocalFullPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && !IsNetworkPath(path);

    /// <summary>
    /// Cleans a settings file that came from outside: removes shortcuts and pins that are not <see cref="Allowed"/> and empties
    /// every "Arguments" next to a target, so a backup can never carry a command line.
    /// </summary>
    internal static byte[] Clean(byte[] json)
    {
        var root = JsonNode.Parse(json);
        if (root is null) return json;
        Walk(root);
        return System.Text.Encoding.UTF8.GetBytes(root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private static void Walk(JsonNode node)
    {
        switch (node)
        {
            case JsonArray array:
                for (var i = array.Count - 1; i >= 0; i--)
                {
                    if (array[i] is JsonObject item && Target(item) is { } target && !Allowed(target)) { array.RemoveAt(i); continue; }
                    if (array[i] is { } child) Walk(child);
                }
                break;
            case JsonObject obj:
                if (Target(obj) is not null)
                    foreach (var key in obj.Select(p => p.Key).Where(k => k.Equals("Arguments", StringComparison.OrdinalIgnoreCase)).ToList())
                        obj[key] = null;
                foreach (var child in obj.Select(p => p.Value).OfType<JsonNode>().ToList()) Walk(child);
                break;
        }
    }

    private static string? Target(JsonObject obj) =>
        obj.FirstOrDefault(p => p.Key.Equals("Target", StringComparison.OrdinalIgnoreCase)).Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
