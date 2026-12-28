using System.IO;

namespace Dockhaven.Services;

/// <summary>What a pinned folder does when clicked, besides the dock's older list menu: a grid card ("stack") or File Explorer.</summary>
public sealed record FolderStackSetting(string Mode = FolderStacks.Stack, string Sort = FolderStacks.ByDate);

/// <summary>Per-folder choice for dock folders: show a stack (grid card), open in File Explorer, or the older list menu (no entry saved).</summary>
public static class FolderStacks
{
    // "files" is the value older settings saved for the removed Files app; it now means File Explorer.
    public const string Stack = "stack", Explorer = "files", ByName = "name", ByDate = "date";
    internal const int MaxFolders = 100;

    /// <summary>The saved choice for a folder, or null for the older list menu.</summary>
    internal static FolderStackSetting? For(IReadOnlyDictionary<string, FolderStackSetting>? saved, string folder)
    {
        if (saved is null || string.IsNullOrWhiteSpace(folder)) return null;
        var key = Normalize(folder);
        foreach (var (path, setting) in saved)
            if (string.Equals(Normalize(path), key, StringComparison.OrdinalIgnoreCase)) return setting;
        return null;
    }

    /// <summary>The list with one folder's choice set (null removes it, so the folder goes back to the older menu).</summary>
    internal static IReadOnlyDictionary<string, FolderStackSetting>? With(IReadOnlyDictionary<string, FolderStackSetting>? saved, string folder, FolderStackSetting? setting)
    {
        var key = Normalize(folder);
        var copy = (saved ?? new Dictionary<string, FolderStackSetting>()).Where(pair => !string.Equals(Normalize(pair.Key), key, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        if (setting is not null) copy[folder] = setting;
        return copy.Count == 0 ? null : copy;
    }

    /// <summary>What a settings file may hold: real-looking paths, known modes and sorts, at most <see cref="MaxFolders"/>; anything else is dropped.</summary>
    internal static IReadOnlyDictionary<string, FolderStackSetting>? Clean(IReadOnlyDictionary<string, FolderStackSetting>? saved)
    {
        if (saved is null) return null;
        var clean = new Dictionary<string, FolderStackSetting>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, setting) in saved)
        {
            if (clean.Count >= MaxFolders) break;
            if (string.IsNullOrWhiteSpace(path) || path.Length > 260 || path.Any(char.IsControl) || setting is null) continue;
            clean[path] = new FolderStackSetting(setting.Mode is Stack or Explorer ? setting.Mode : Stack, setting.Sort is ByName ? ByName : ByDate);
        }
        return clean;
    }

    private static string Normalize(string path) => path.Trim().TrimEnd('\\', '/');

    /// <summary>
    /// What dropping files on a stack does, as Explorer does: Ctrl copies, Shift moves, otherwise the same drive moves and another drive
    /// copies. Dropping files that already live in that folder changes nothing.
    /// </summary>
    internal static DropAction Drop(IReadOnlyList<string> files, string folder, bool control, bool shift)
    {
        if (files.Count == 0 || files.Any(file => string.IsNullOrWhiteSpace(file))) return DropAction.None;
        var target = Normalize(folder);
        if (files.All(file => string.Equals(Path.GetDirectoryName(Normalize(file)), target, StringComparison.OrdinalIgnoreCase)) && !control) return DropAction.None;
        // A folder dropped into itself or into one of its own subfolders would loop. The names alone say so (what a folder is in
        // is a folder), so no disk is asked while something is dragged over.
        if (files.Any(file => string.Equals(Normalize(file), target, StringComparison.OrdinalIgnoreCase)
            || target.StartsWith(Normalize(file) + "\\", StringComparison.OrdinalIgnoreCase))) return DropAction.None;
        if (control) return DropAction.Copy;
        if (shift) return DropAction.Move;
        return string.Equals(Path.GetPathRoot(files[0]), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase) ? DropAction.Move : DropAction.Copy;
    }

    /// <summary>The action within what the source of a drag allows: a copy where it allows no move, nothing where it allows neither.</summary>
    internal static DropAction Within(DropAction action, System.Windows.DragDropEffects allowed)
    {
        if (action == DropAction.Move && !allowed.HasFlag(System.Windows.DragDropEffects.Move)) action = DropAction.Copy;
        return action == DropAction.Copy && !allowed.HasFlag(System.Windows.DragDropEffects.Copy) ? DropAction.None : action;
    }

    public enum DropAction { None, Copy, Move }
}
