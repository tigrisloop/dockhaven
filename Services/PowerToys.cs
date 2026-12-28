using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>PowerToys as far as the dock asks about it: whether it runs, and its settings, read and never written.</summary>
internal static class PowerToys
{
    /// <summary>Where PowerToys keeps its settings.</summary>
    internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys");

    /// <summary>A settings file that is closed, not started with Windows or removed leaves its tools off: this says which.</summary>
    internal static bool Running()
    {
        var running = Process.GetProcessesByName("PowerToys");
        foreach (var process in running) process.Dispose();
        return running.Length > 0;
    }

    /// <summary>A settings file, opened so that PowerToys can go on writing it. Null when there is none, empty when it cannot be read or is over 1 MB.</summary>
    internal static string? Text(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 1024 * 1024) return "";
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Whether Find My Mouse and CursorHide (AutoHideCursor) are at work; no to both when PowerToys does not run or there is nothing to read.</summary>
    internal static (bool Find, bool Hide) MouseTools(string? folder = null, Func<bool>? running = null)
    {
        var on = Enabled(["FindMyMouse", "AutoHideCursor"], folder, running);
        return (on[0], on[1]);
    }

    /// <summary>Whether Shortcut Guide is at work: it too can open for a held Windows key.</summary>
    internal static bool ShortcutGuide(string? folder = null, Func<bool>? running = null) => Enabled(["Shortcut Guide"], folder, running)[0];

    private static bool[] Enabled(string[] modules, string? folder, Func<bool>? running)
    {
        var none = new bool[modules.Length];
        if (Text(Path.Combine(folder ?? Folder, "settings.json")) is not { Length: > 0 } text) return none;
        try
        {
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("enabled", out var enabled)
                || enabled.ValueKind != JsonValueKind.Object) return none;
            bool[] on = [.. modules.Select(module => enabled.TryGetProperty(module, out var value) && value.ValueKind == JsonValueKind.True)];
            return on.Contains(true) && (running ?? Running)() ? on : none;
        }
        catch (JsonException) { return none; }
    }
}
