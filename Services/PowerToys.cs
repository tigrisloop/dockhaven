using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>PowerToys' own settings: read, never written.</summary>
internal static class PowerToys
{
    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys");

    /// <summary>Whether Find My Mouse and CursorHide (AutoHideCursor) are switched on; no to both when there is nothing to read.</summary>
    internal static (bool Find, bool Hide) MouseTools(string? folder = null)
    {
        try
        {
            using var file = new FileStream(Path.Combine(folder ?? Folder, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var json = JsonDocument.Parse(file);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("enabled", out var enabled)
                || enabled.ValueKind != JsonValueKind.Object) return default;
            bool On(string module) => enabled.TryGetProperty(module, out var value) && value.ValueKind == JsonValueKind.True;
            return (On("FindMyMouse"), On("AutoHideCursor"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return default; }
    }
}
