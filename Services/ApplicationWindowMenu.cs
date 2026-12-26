using System.Runtime.InteropServices;
using System.Text;

namespace Dockhaven.Services;

/// <summary>One step of the way to a menu entry: where it stands in its menu and what it says.</summary>
public sealed record WindowMenuStep(int Position, string Label);

/// <summary>A command of a window's own menu. It is found again by the texts on the way to it, never by a stored number.</summary>
public sealed record WindowMenuCommand(nint Window, IReadOnlyList<WindowMenuStep> Path, string Shortcut)
{
    public string Label => Path[^1].Label;
}

/// <summary>
/// Reads and runs the classic (Win32) menu of another window, without injecting into it. Every message has a time limit, so a
/// hung program holds nothing up. Call it off the UI thread.
/// </summary>
public static class ApplicationWindowMenu
{
    private const uint ByPosition = 0x400, Disabled = 0x1 | 0x2, SeparatorFlag = 0x800;
    private const uint Command = 0x0111, InitMenu = 0x0116, InitMenuPopup = 0x0117, UninitMenuPopup = 0x0125,
        MenuCommand = 0x0126, EnterMenuLoop = 0x0211, ExitMenuLoop = 0x0212;
    private const int MaxItems = 2000, MaxDepth = 6, MessageLimit = 200, ReadLimit = 1500;

    /// <summary>Every entry that can be run now, in menu order. Submenus that a program fills when they open are filled first.</summary>
    public static IReadOnlyList<WindowMenuCommand> Read(nint window, CancellationToken cancel = default)
    {
        var menu = IsWindow(window) ? GetMenu(window) : 0;
        if (menu == 0) return [];
        var until = Environment.TickCount64 + ReadLimit;
        var found = new List<WindowMenuCommand>();
        var left = MaxItems;
        Send(window, InitMenu, menu, 0);
        Walk(menu, []);
        return found;

        void Walk(nint current, IReadOnlyList<WindowMenuStep> parents)
        {
            var count = GetMenuItemCount(current);
            for (var position = 0; position < count && left > 0; position++, left--)
            {
                if (cancel.IsCancellationRequested || Environment.TickCount64 > until) return;
                if (Entry(current, position) is not { Enabled: true } entry) continue;
                IReadOnlyList<WindowMenuStep> path = [.. parents, new WindowMenuStep(position, entry.Label)];
                if (entry.Submenu == 0)
                {
                    if (GetMenuItemID(current, position) != uint.MaxValue) found.Add(new(window, path, entry.Shortcut));
                }
                else if (path.Count < MaxDepth)
                {
                    Send(window, InitMenuPopup, entry.Submenu, position);
                    Walk(entry.Submenu, path);
                    Send(window, UninitMenuPopup, entry.Submenu, 0);
                }
            }
        }
    }

    /// <summary>
    /// Runs the command the way the menu itself would, inside a menu loop: some programs ignore a bare WM_COMMAND. False, and
    /// nothing is run, when an entry on the way no longer says what it said, is grayed, or the program does not answer.
    /// </summary>
    public static bool Invoke(WindowMenuCommand command)
    {
        var window = command.Window;
        var menu = IsWindow(window) && IsWindowEnabled(window) ? GetMenu(window) : 0;
        if (menu == 0 || !Send(window, EnterMenuLoop, 0, 0)) return false;
        var opened = new Stack<nint>();
        try
        {
            if (!Send(window, InitMenu, menu, 0)) return false;
            var current = menu;
            for (var level = 0; level < command.Path.Count; level++)
            {
                var step = command.Path[level];
                if (Entry(current, step.Position) is not { Enabled: true } entry || entry.Label != step.Label) return false;
                if (level == command.Path.Count - 1)
                {
                    var id = GetMenuItemID(current, step.Position);
                    if (entry.Submenu != 0 || id == uint.MaxValue) return false;
                    // Not waited for: a command may open a dialog that stays.
                    var info = new MenuInfo { Size = Marshal.SizeOf<MenuInfo>(), Mask = 0x10 /* MIM_STYLE */ };
                    return GetMenuInfo(menu, ref info) && (info.Style & 0x08000000 /* MNS_NOTIFYBYPOS */) != 0
                        ? SendNotifyMessage(window, MenuCommand, step.Position, current)
                        : SendNotifyMessage(window, Command, (nint)(id & 0xFFFF), 0);
                }
                if (entry.Submenu == 0 || !Send(window, InitMenuPopup, entry.Submenu, step.Position)) return false;
                opened.Push(current = entry.Submenu);
            }
            return false;
        }
        finally
        {
            while (opened.TryPop(out var submenu)) Send(window, UninitMenuPopup, submenu, 0);
            Send(window, ExitMenuLoop, 0, 0);
        }
    }

    /// <summary>The entry at a position, or null for a separator, a drawn entry without text, or no entry at all.</summary>
    private static (string Label, string Shortcut, nint Submenu, bool Enabled)? Entry(nint menu, int position)
    {
        var state = GetMenuState(menu, (uint)position, ByPosition);
        if (state == uint.MaxValue) return null;
        var submenu = GetSubMenu(menu, position);
        // For a submenu the high byte of the state is its number of entries, which may look like the separator bit.
        if (submenu == 0 && (state & SeparatorFlag) != 0) return null;
        var text = new StringBuilder(512);
        if (GetMenuString(menu, (uint)position, text, text.Capacity, ByPosition) <= 0) return null;
        var parts = text.ToString().Split('\t', 2);
        var label = string.Join('&', parts[0].Split("&&").Select(piece => piece.Replace("&", ""))).Trim();
        if (label.Length == 0) return null;
        return (label, parts.Length > 1 ? parts[1].Trim() : "", submenu, (state & Disabled) == 0);
    }

    private static bool Send(nint window, uint message, nint wParam, nint lParam) =>
        SendMessageTimeout(window, message, wParam, lParam, 0x2 /* SMTO_ABORTIFHUNG */, MessageLimit, out _) != 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct MenuInfo
    {
        public int Size, Mask;
        public uint Style, MaxHeight;
        public nint Background;
        public uint HelpId;
        public nuint Data;
    }

    [DllImport("user32.dll")] private static extern nint GetMenu(nint window);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] private static extern uint GetMenuItemID(nint menu, int position);
    [DllImport("user32.dll")] private static extern nint GetSubMenu(nint menu, int position);
    [DllImport("user32.dll")] private static extern uint GetMenuState(nint menu, uint item, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMenuString(nint menu, uint item, StringBuilder text, int count, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMenuInfo(nint menu, ref MenuInfo info);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll", EntryPoint = "SendNotifyMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam,
        uint flags, uint timeout, out nuint result);
}
