using System.Runtime.InteropServices;

namespace Dockhaven.Services;

/// <summary>Opens the Windows Properties dialog for a file.</summary>
internal static class ShellProperties
{
    private const uint InvokeIdList = 0x0000000C;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int Size;
        public uint Mask;
        public nint Window;
        public string Verb;
        public string File;
        public string? Parameters;
        public string? Directory;
        public int Show;
        public nint Instance;
        public nint IdList;
        public string? Class;
        public nint ClassKey;
        public uint HotKey;
        public nint Icon;
        public nint Process;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellExecuteEx(ref ShellExecuteInfo info);

    /// <summary>True when Windows accepted the request. The dialog is owned by the shell, so this returns at once.</summary>
    internal static bool Show(string path)
    {
        var info = new ShellExecuteInfo
        {
            Size = Marshal.SizeOf<ShellExecuteInfo>(), Mask = InvokeIdList,
            Verb = "properties", File = path, Show = 5
        };
        return ShellExecuteEx(ref info);
    }
}
