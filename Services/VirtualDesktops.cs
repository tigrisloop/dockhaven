using System.Runtime.InteropServices;
using System.IO;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>Windows virtual desktops ("Spaces"): which one is current and whether a window is on it.</summary>
public static class VirtualDesktops
{
    [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(nint topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool onCurrent);
        [PreserveSig] int GetWindowDesktopId(nint topLevelWindow, out Guid desktopId);
        [PreserveSig] int MoveWindowToDesktop(nint topLevelWindow, ref Guid desktopId);
    }

    [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
    private class VirtualDesktopManager;

    private static IVirtualDesktopManager? _manager;
    private static bool _failed;

    private static IVirtualDesktopManager? Manager
    {
        get
        {
            if (_manager is not null || _failed) return _manager;
            try
            {
                _manager = (IVirtualDesktopManager)new VirtualDesktopManager();
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                _failed = true;
            }
            return _manager;
        }
    }

    /// <summary>True when the window is on the current desktop (also when it cannot be told).</summary>
    public static bool IsOnCurrent(nint window) => TryIsOnCurrent(window) != false;

    internal static bool? TryIsOnCurrent(nint window)
    {
        try
        {
            return Manager is { } manager && manager.IsWindowOnCurrentVirtualDesktop(window, out var on) == 0 ? on : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static readonly int Session = System.Diagnostics.Process.GetCurrentProcess().SessionId; // asking takes a list of every process; it never changes

    /// <summary>
    /// The current desktop's id as 32 hex digits, or null when Windows does not say. Windows 10 keeps it under Explorer\VirtualDesktops;
    /// Windows 11 also under Explorer\SessionInfo\&lt;session&gt;\VirtualDesktops (and later builds only there), so both are read, newest
    /// place first; the desktop of the window in front is the last resort.
    /// </summary>
    public static string? CurrentId()
    {
        try
        {
            foreach (var path in new[]
            {
                $@"Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\{Session}\VirtualDesktops",
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops"
            })
            {
                using var key = Registry.CurrentUser.OpenSubKey(path);
                if (IdOf(key?.GetValue("CurrentVirtualDesktop") as byte[]) is { } id) return id;
            }
            var foreground = GetForegroundWindow();
            if (foreground != 0 && Manager is { } manager && manager.GetWindowDesktopId(foreground, out var actual) == 0 && actual != Guid.Empty)
                return actual.ToString("N");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or COMException or InvalidOperationException)
        {
            return null;
        }
        return null;
    }

    /// <summary>The 16 bytes Windows stores for a desktop as 32 lower-case hex digits; null for anything else (including all zeros).</summary>
    internal static string? IdOf(byte[]? bytes) =>
        bytes is { Length: 16 } && bytes.Any(b => b != 0) ? new Guid(bytes).ToString("N") : null;

    /// <summary>The current desktop's number (from 1) and how many there are, or null when Windows does not say.</summary>
    public static (int Current, int Count)? Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops");
            if (key?.GetValue("VirtualDesktopIDs") is not byte[] ids || ids.Length < 16 || ids.Length % 16 != 0) return null;
            var count = ids.Length / 16;
            var current = count == 1 ? 0 : -1;
            var id = key.GetValue("CurrentVirtualDesktop") as byte[];
            var foreground = GetForegroundWindow();
            if (foreground != 0 && Manager is { } manager && manager.GetWindowDesktopId(foreground, out var actual) == 0 && actual != Guid.Empty)
                id = actual.ToByteArray();
            if (id is { Length: 16 })
            {
                for (var i = 0; i < count; i++)
                {
                    if (ids.AsSpan(i * 16, 16).SequenceEqual(id)) { current = i; break; }
                }
            }
            return current < 0 ? null : (current + 1, count);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or COMException)
        {
            return null;
        }
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

    /// <summary>One virtual desktop: its id (32 hex digits) and the name Windows keeps for it (empty when it has none).</summary>
    public sealed record Desktop(string Id, string Name);

    /// <summary>
    /// Every desktop in order, from the registry (read only, the same place on Windows 10 and 11): ids, and the names set in Task View.
    /// Empty when Windows does not say. No undocumented interface is used.
    /// </summary>
    public static IReadOnlyList<Desktop> List()
    {
        try
        {
            const string root = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
            using var key = Registry.CurrentUser.OpenSubKey(root);
            if (key?.GetValue("VirtualDesktopIDs") is not byte[] ids || ids.Length < 16 || ids.Length % 16 != 0) return [];
            var list = new List<Desktop>();
            for (var offset = 0; offset < ids.Length && list.Count < 20; offset += 16)
            {
                var guid = new Guid(ids.AsSpan(offset, 16));
                using var named = key.OpenSubKey(@"Desktops\{" + guid.ToString().ToUpperInvariant() + "}");
                list.Add(new Desktop(guid.ToString("N"), (named?.GetValue("Name") as string)?.Trim() ?? ""));
            }
            return list;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    /// <summary>The desktop a window is on (32 hex digits), or null when Windows does not say.</summary>
    public static string? DesktopOf(nint window)
    {
        try { return Manager is { } manager && manager.GetWindowDesktopId(window, out var id) == 0 && id != Guid.Empty ? id.ToString("N") : null; }
        catch (COMException) { return null; }
    }

    /// <summary>How to get from desktop <paramref name="current"/> to <paramref name="target"/> (both from 0): right or left, and how many steps.</summary>
    public static (bool Right, int Steps) SwitchSteps(int current, int target) => (target > current, Math.Abs(target - current));

    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);

    /// <summary>
    /// Switches to desktop <paramref name="target"/> (from 0) with Win+Ctrl+Left/Right, once per step. Windows has no public call for this and the
    /// internal interfaces change between builds, so the shortcut Windows itself documents is used on every build. False when the current desktop is unknown.
    /// </summary>
    public static bool SwitchTo(int target)
    {
        if (Read() is not { } now || target < 0 || target >= now.Count) return false;
        var (right, steps) = SwitchSteps(now.Current - 1, target);
        const byte win = 0x5B, control = 0x11, left = 0x25, rightKey = 0x27;
        const uint up = 0x2;
        for (var i = 0; i < steps; i++)
        {
            var arrow = right ? rightKey : left;
            keybd_event(win, 0, 0, 0);
            keybd_event(control, 0, 0, 0);
            keybd_event(arrow, 0, 0, 0);
            keybd_event(arrow, 0, up, 0);
            keybd_event(control, 0, up, 0);
            keybd_event(win, 0, up, 0);
        }
        return true;
    }

#if DEBUG
    internal static bool MoveProbeToAnotherDesktop(nint window)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops");
        if (key?.GetValue("VirtualDesktopIDs") is not byte[] ids || ids.Length < 32 || ids.Length % 16 != 0
            || Manager is not { } manager || manager.GetWindowDesktopId(window, out var current) != 0) return false;
        for (var offset = 0; offset < ids.Length; offset += 16)
        {
            var target = new Guid(ids.AsSpan(offset, 16));
            if (target != current && manager.MoveWindowToDesktop(window, ref target) == 0) return true;
        }
        return false;
    }
#endif
}
