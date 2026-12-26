using System.IO;

namespace Dockhaven.Services;

/// <summary>Where the keyboard is: the window in front, the control with the focus and its parent, and what the thread is doing.</summary>
internal readonly record struct KeyboardFocus(string Window, string Control, string Parent, uint Flags, bool Caret);

internal enum ShellPlace { None, Folder, Desktop }

/// <summary>
/// The files selected in File Explorer or on the desktop. Anything unsure gives nothing: showing the wrong file is worse than
/// showing none.
/// </summary>
internal static class ExplorerSelection
{
    private const int MostFiles = 100;

    /// <summary>
    /// The file list only: not the rename box, the address or search box, the folder tree, a menu or a file dialog. The list is
    /// the control right inside the shell's view.
    /// </summary>
    internal static ShellPlace PlaceOf(in KeyboardFocus focus)
    {
        // GUI_CARETBLINKING, GUI_INMOVESIZE, GUI_INMENUMODE, GUI_SYSTEMMENUMODE, GUI_POPUPMENUMODE
        if (focus.Caret || (focus.Flags & 0x1F) != 0 || focus.Parent != "SHELLDLL_DefView" || focus.Control is not ("DirectUIHWND" or "SysListView32"))
            return ShellPlace.None;
        return focus.Window switch
        {
            "CabinetWClass" => ShellPlace.Folder,
            "Progman" or "WorkerW" => ShellPlace.Desktop,
            _ => ShellPlace.None
        };
    }

    /// <summary>
    /// Windows 11 lists every tab with the same window handle. Only the one whose view holds the keyboard is the visible one;
    /// with none, or more than one, the answer is -1.
    /// </summary>
    internal static int VisibleTab(IReadOnlyList<(nint Window, bool HoldsFocus)> tabs, nint window)
    {
        var found = -1;
        for (var i = 0; i < tabs.Count; i++)
        {
            if (tabs[i].Window != window || !tabs[i].HoldsFocus) continue;
            if (found >= 0) return -1;
            found = i;
        }
        return found;
    }

    /// <summary>Files with a path: no folder (a zip counts as one), no Recycle Bin, phone or other thing without a file behind it.</summary>
    internal static string[] Previewable(IEnumerable<(string? Path, bool Folder)> items) =>
        [.. items.Where(item => !item.Folder && Path.IsPathFullyQualified(item.Path ?? "")).Select(item => item.Path!).Take(MostFiles)];
}
