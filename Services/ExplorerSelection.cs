using System.IO;
using System.Runtime.InteropServices;
using System.Text;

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

    /// <summary>
    /// The files selected in the window in front, or null when Space was not for them. Call on a single-threaded apartment:
    /// Explorer is asked through IShellWindows, which can take as long as Explorer takes to answer.
    /// </summary>
    internal static string[]? Read(nint window)
    {
        if (IsHungAppWindow(window)) return null;
        var gui = new GuiThread { Size = Marshal.SizeOf<GuiThread>() };
        if (!GetGUIThreadInfo(GetWindowThreadProcessId(window, out _), ref gui) || gui.Focus == 0) return null;
        var place = PlaceOf(new(ClassOf(window), ClassOf(gui.Focus), ClassOf(GetAncestor(gui.Focus, 1 /* GA_PARENT */)), gui.Flags, gui.Caret != 0));
        if (place == ShellPlace.None) return null;

        var taken = new List<object?>();
        try
        {
            var shell = (IShellWindows)Keep(taken, Activator.CreateInstance(Type.GetTypeFromCLSID(ShellWindowsClass, throwOnError: true)!))!;
            var browser = place == ShellPlace.Desktop ? Desktop(shell, gui.Focus, taken) : Tab(shell, window, gui.Focus, taken);
            return browser is null ? null : Selected(browser, taken);
        }
        finally
        {
            foreach (var com in taken)
                if (com is not null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com);
        }
    }

    private static object? Keep(List<object?> taken, object? com)
    {
        taken.Add(com);
        return com;
    }

    private static object? Tab(IShellWindows shell, nint window, nint focus, List<object?> taken)
    {
        var browsers = new List<object>();
        var tabs = new List<(nint, bool)>();
        for (int i = 0, count = shell.Count; i < count; i++)
        {
            if (Keep(taken, shell.Item(i)) is not { } browser) continue;
            var handle = (nint)Convert.ToInt64(((dynamic)browser).HWND);
            browsers.Add(browser);
            tabs.Add((handle, handle == window && Holds(browser, focus, taken)));
        }
        var found = VisibleTab(tabs, window);
        return found < 0 ? null : browsers[found];
    }

    private static object? Desktop(IShellWindows shell, nint focus, List<object?> taken)
    {
        object location = 0 /* CSIDL_DESKTOP */, root = Type.Missing;
        var browser = Keep(taken, shell.FindWindowSW(ref location, ref root, 8 /* SWC_DESKTOP */, out _, 1 /* SWFO_NEEDDISPATCH */));
        return browser is not null && Holds(browser, focus, taken) ? browser : null;
    }

    /// <summary>Whether the keyboard is inside this browser's view. A tab in the background is hidden and holds nothing.</summary>
    private static bool Holds(object browser, nint focus, List<object?> taken)
    {
        var view = ViewOf(browser, taken);
        return view != 0 && IsWindowVisible(view) && IsChild(view, focus);
    }

    /// <summary>The window of the view a browser shows now, or 0.</summary>
    internal static nint ViewOf(object browser, List<object?> taken)
    {
        if (browser is not IServiceProvider services) return 0;
        Guid service = TopLevelBrowser, wanted = typeof(IShellBrowser).GUID;
        if (services.QueryService(ref service, ref wanted, out var found) != 0 || Keep(taken, found) is not IShellBrowser shell) return 0;
        if (shell.QueryActiveShellView(out var view) != 0 || Keep(taken, view) is not IShellView window) return 0;
        return window.GetWindow(out var handle) == 0 ? handle : 0;
    }

    private static string[] Selected(object browser, List<object?> taken)
    {
        dynamic document = Keep(taken, (object)((dynamic)browser).Document)!;
        dynamic items = Keep(taken, (object)document.SelectedItems())!;
        var found = new List<(string?, bool)>();
        for (int i = 0, count = Math.Min((int)items.Count, MostFiles); i < count; i++)
        {
            dynamic item = Keep(taken, (object)items.Item(i))!;
            found.Add(((string?)item.Path, (bool)item.IsFolder));
        }
        return Previewable(found);
    }

    private static string ClassOf(nint window)
    {
        var name = new StringBuilder(256);
        return GetClassNameW(window, name, name.Capacity) > 0 ? name.ToString() : "";
    }

    private static readonly Guid ShellWindowsClass = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid TopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837"); // SID_STopLevelBrowser

    // The members before the ones used here only hold their places in the table.
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    internal interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object? Item(object index);
        void NewEnum();
        void Register();
        void RegisterPending();
        void Revoke();
        void OnNavigate();
        void OnActivated();
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object? FindWindowSW(ref object location, ref object root, int kind, out int window, int options);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid wanted, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow();
        void ContextSensitiveHelp();
        void InsertMenusSB();
        void SetMenuSB();
        void RemoveMenusSB();
        void SetStatusTextSB();
        void EnableModelessSB();
        void TranslateAcceleratorSB();
        void BrowseObject();
        void GetViewStateStream();
        void GetControlWindow();
        void SendControlMsg();
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object? view);
    }

    // IShellView, as far as used: GetWindow comes from IOleWindow, which Explorer does not hand to another process by itself.
    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        [PreserveSig] int GetWindow(out nint window);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThread
    {
        public int Size;
        public uint Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, StringBuilder name, int length);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern bool IsChild(nint parent, nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint window);
}
