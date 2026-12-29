using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// Which keys PowerToys FancyZones takes for itself, so that a window command does not fight it for them. Only its own settings
/// file is read, never changed; what the file does not say is as FancyZones has it out of the box.
/// </summary>
internal static class FancyZones
{
    /// <summary>What it takes as things are now: look once, then ask for each shortcut. Nothing while it is not running.</summary>
    internal static Func<KeyChord, bool> Now()
    {
        if (!Running()) return _ => false;
        var settings = ReadSettings();
        return chord => Uses(settings, chord);
    }

    internal static bool Running()
    {
        var running = Process.GetProcessesByName("PowerToys.FancyZones");
        foreach (var process in running) process.Dispose();
        return running.Length > 0;
    }

    private static string? ReadSettings()
    {
        try
        {
            return File.ReadAllText(Path.Combine(DataFolder.LocalAppData,
                "Microsoft", "PowerToys", "FancyZones", "settings.json"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Whether FancyZones with this settings file takes these keys.</summary>
    internal static bool Uses(string? settings, KeyChord chord)
    {
        JsonDocument? file = null;
        try { file = settings is null ? null : JsonDocument.Parse(settings); }
        catch (JsonException) { }
        using (file)
        {
            var properties = file is not null && file.RootElement.ValueKind == JsonValueKind.Object
                && file.RootElement.TryGetProperty("properties", out var found) ? found : default;
            var (modifiers, key) = chord;
            var held = modifiers & (KeyChord.Win | KeyChord.Ctrl | KeyChord.Alt);
            const uint all = KeyChord.Win | KeyChord.Ctrl | KeyChord.Alt;
            // Win with an arrow (Alt too, but not Ctrl or Shift), or Win+Ctrl+Alt with one, while it overrides Windows' snapping.
            if (key is >= 0x25 and <= 0x28 && (held == all || (modifiers & (KeyChord.Win | KeyChord.Ctrl | KeyChord.Shift)) == KeyChord.Win)
                && On(properties, "fancyzones_overrideSnapHotkeys", false)) return true;
            // Win+Ctrl+Alt with a digit switches the saved layouts.
            if (key is >= '0' and <= '9' or >= 0x60 and <= 0x69 && modifiers == all && On(properties, "fancyzones_quickLayoutSwitch", true)) return true;
            if (chord == Hotkey(properties, "fancyzones_editor_hotkey", new(KeyChord.Win | KeyChord.Shift, 0xC0 /* ` */))) return true;
            if (On(properties, "fancyzones_windowSwitching", true)
                && (chord == Hotkey(properties, "fancyzones_nextTab_hotkey", new(KeyChord.Win, 0x22 /* Page Down */))
                    || chord == Hotkey(properties, "fancyzones_prevTab_hotkey", new(KeyChord.Win, 0x21 /* Page Up */)))) return true;
            return On(properties, "fancyzones_monitorRotation", false) && chord == Hotkey(properties, "fancyzones_monitorRotation_hotkey", new(KeyChord.Alt, 'X'));
        }
    }

    private static JsonElement? Value(JsonElement properties, string name) =>
        properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(name, out var entry)
        && entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("value", out var value) ? value : null;

    private static bool On(JsonElement properties, string name, bool usual) =>
        Value(properties, name) is { ValueKind: JsonValueKind.True or JsonValueKind.False } value ? value.GetBoolean() : usual;

    private static KeyChord Hotkey(JsonElement properties, string name, KeyChord usual)
    {
        if (Value(properties, name) is not { ValueKind: JsonValueKind.Object } value
            || !value.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out var key)) return usual;
        var modifiers = 0u;
        foreach (var (field, bit) in new[] { ("win", KeyChord.Win), ("ctrl", KeyChord.Ctrl), ("alt", KeyChord.Alt), ("shift", KeyChord.Shift) })
            if (value.TryGetProperty(field, out var down) && down.ValueKind == JsonValueKind.True) modifiers |= bit;
        return new(modifiers, key);
    }
}
