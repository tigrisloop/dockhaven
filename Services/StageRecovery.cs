using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Dockhaven.Services;

// Restore windows parked by a previous release that exited while Stage mode was active.
internal static class StageRecovery
{
    private static string RecoveryPath => Path.Combine(DataFolder.Root, "stage-recovery.json");

    internal static void RecoverAfterCrash()
    {
        try
        {
            if (!File.Exists(RecoveryPath)) return;
            var saved = FromJson(File.ReadAllText(RecoveryPath));
            foreach (var entry in saved.Take(64))
                if (IsWindow((nint)entry.Handle) && OwnerProcess((nint)entry.Handle) == entry.ProcessId && entry.Placement.Normal.Right > entry.Placement.Normal.Left)
                    Restore((nint)entry.Handle, entry.Placement);
        }
        // Startup must never fail on an old file: whatever is wrong with it, say so in the log and go on.
        catch (Exception ex) { AppLog.Write("Stage recovery: " + ex.Message); }
        TryDelete();
    }

    private static void Restore(nint window, NativePlacement placement)
    {
        if (!IsWindow(window)) return;
        placement.Length = Marshal.SizeOf<NativePlacement>();
        SetWindowPlacement(window, ref placement);
    }

    internal sealed record Saved(long Handle, int ProcessId, NativePlacement Placement);

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    internal static string ToJson(IEnumerable<Saved> entries) => JsonSerializer.Serialize(entries.ToList(), Json);
    /// <summary>The saved windows; an entry that is JSON null (a damaged or hand-edited file) is dropped instead of reaching the caller as null.</summary>
    internal static List<Saved> FromJson(string json) => (JsonSerializer.Deserialize<List<Saved?>>(json, Json) ?? []).OfType<Saved>().ToList();

    private static void TryDelete()
    {
        try { File.Delete(RecoveryPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static int OwnerProcess(nint window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return (int)pid;
    }

    // ---- Windows ----

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect(int left, int top, int right, int bottom)
    {
        public int Left = left, Top = top, Right = right, Bottom = bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePlacement
    {
        public int Length, Flags, ShowCommand;
        public int MinX, MinY, MaxX, MaxY;
        public NativeRect Normal;
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPlacement(nint window, ref NativePlacement placement);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
