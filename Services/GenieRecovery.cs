using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Dockhaven.Services;

/// <summary>
/// The Genie animation hides another program's window by making it fully transparent for about half a second. If Dockhaven dies in that time the
/// window would stay invisible, so the windows it is hiding are written to a small file while they are hidden (and the file is removed when none
/// is), and the next start gives them their look back.
/// </summary>
internal static class GenieRecovery
{
    internal sealed record Hidden(long Handle, int ProcessId, int Style);

    private static string JournalPath => Path.Combine(DataFolder.Root, "genie-hidden.json");

    internal static string ToJson(IEnumerable<Hidden> entries) => JsonSerializer.Serialize(entries.ToList());

    internal static List<Hidden> FromJson(string json) => (JsonSerializer.Deserialize<List<Hidden?>>(json) ?? []).OfType<Hidden>().ToList();

    /// <summary>Records the windows hidden right now (none: the file goes away).</summary>
    internal static void Write(IReadOnlyDictionary<nint, int> hidden)
    {
        try
        {
            if (hidden.Count == 0) { File.Delete(JournalPath); return; }
            File.WriteAllText(JournalPath, ToJson(hidden.Select(pair => new Hidden(pair.Key, OwnerProcess(pair.Key), pair.Value))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>At start: gives back the look of windows a previous run was hiding when it ended.</summary>
    internal static void RecoverAfterCrash()
    {
        try
        {
            if (!File.Exists(JournalPath)) return;
            foreach (var entry in FromJson(File.ReadAllText(JournalPath)).Take(16))
            {
                var window = (nint)entry.Handle;
                if (!IsWindow(window) || OwnerProcess(window) != entry.ProcessId) continue;
                SetLayeredWindowAttributes(window, 0, 255, 2 /* LWA_ALPHA */);
                // Only the layered setting the effect added goes. One that was there before (a per-app opacity) is never written
                // back: Recovery may have taken it away since, and a layered window without its setting cannot be seen.
                if ((entry.Style & 0x00080000 /* WS_EX_LAYERED */) == 0)
                    SetWindowLong(window, -20 /* GWL_EXSTYLE */, GetWindowLong(window, -20) & ~0x00080000);
                RedrawWindow(window, 0, 0, 0x0001 | 0x0004 | 0x0400 | 0x0080 /* ERASE | INVALIDATE | FRAME | ALLCHILDREN */);
            }
        }
        catch (Exception ex) { AppLog.Write("Genie recovery: " + ex.Message); }
        try { File.Delete(JournalPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static int OwnerProcess(nint window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return (int)pid;
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool RedrawWindow(nint window, nint rect, nint region, uint flags);
}
