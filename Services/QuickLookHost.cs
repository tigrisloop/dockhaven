using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>Space in File Explorer or on the desktop opens the file preview.</summary>
internal sealed class QuickLookHost
{
    /// <summary>
    /// Whether PowerToys Peek opens on Space: PowerToys runs, Peek is on, and its Space option is on. The two texts are its
    /// settings.json and Peek\settings.json, null when there is no such file. Read the way Peek reads them: no settings of its
    /// own mean the option is on, settings without the option mean off. A damaged file counts as on.
    /// </summary>
    internal static bool PeekHoldsSpace(string? general, string? peek, bool running)
    {
        if (!running) return false;
        if (Find(general, "enabled", "Peek") is { ValueKind: JsonValueKind.False }) return false;
        if (peek is null) return true;
        try
        {
            using var document = JsonDocument.Parse(peek);
            if (document.RootElement is { ValueKind: JsonValueKind.Object } root && !root.EnumerateObject().Any()) return true;
        }
        catch (JsonException) { return true; }
        return Find(peek, "properties", "EnableSpaceToActivate", "value") is { ValueKind: JsonValueKind.True };
    }

    private static JsonElement? Find(string? json, params string[] path)
    {
        if (json is null) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var node = document.RootElement;
            foreach (var name in path)
                if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(name, out node)) return null;
            return node.Clone();
        }
        catch (JsonException) { return null; }
    }
}
