using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>
/// Hides or enlarges the pointer of Windows, and always knows the way back. SetSystemCursor changes it for every program
/// and it stays changed if Dockhaven dies, so a note is written before the first change: the next start and Dockhaven
/// Recovery read it and reload the person's own pointers (SPI_SETCURSORS). Without the note nothing is changed.
/// Used from one thread.
/// </summary>
internal sealed class CursorControl(CursorControl.ISystem system, string journal)
{
    internal const string JournalName = "pointer-changed.txt"; // Recovery/Recovery.cs reads the same name
    private const int Times = 6;

    /// <summary>What is asked of Windows (tests stand in for it: no test changes the pointer of the PC).</summary>
    internal interface ISystem
    {
        /// <summary>Every system pointer becomes an empty picture.</summary>
        void Hide();
        /// <summary>Every system pointer, as it is now, is drawn this many times as large.</summary>
        void Enlarge(int times);
        /// <summary>The person's own pointers again (SPI_SETCURSORS); false when Windows refuses.</summary>
        bool Reload();
    }

    private enum State { Own, Hidden, Large }

    private State _state;
    private bool _noted;

    internal static CursorControl Create() => new(new Win32(), Path.Combine(DataFolder.Root, JournalName));

    internal bool Hidden => _state == State.Hidden;
    internal bool Large => _state == State.Large;

    internal void Hide()
    {
        if (_state == State.Hidden || !Note()) return;
        _state = State.Hidden;
        system.Hide();
    }

    internal void Grow()
    {
        if (_state == State.Large || !Note()) return;
        Restore(); // Windows hands out the pointer as it is now: a hidden one would grow into nothing
        if (_state != State.Own) return;
        _state = State.Large;
        system.Enlarge(Times);
    }

    /// <summary>The person's own pointer again. When Windows refuses, it is tried again at the next call.</summary>
    internal void Restore()
    {
        if (_state != State.Own && system.Reload()) _state = State.Own;
    }

    /// <summary>No tool changes the pointer any more: put it back and drop the note.</summary>
    internal void Release()
    {
        Restore();
        if (!_noted || _state != State.Own) return;
        _noted = !Forget(journal);
    }

    /// <summary>A dock that was ended left its note: the pointer may still be hidden or large.</summary>
    internal static void RecoverAfterCrash(ISystem? system = null, string? journal = null)
    {
        journal ??= Path.Combine(DataFolder.Root, JournalName);
        if (File.Exists(journal) && (system ?? new Win32()).Reload()) Forget(journal);
    }

    internal static int Size(int chosen, int scaled, int times) => Math.Min(256 /* the most Windows draws */, times * Math.Max(chosen, scaled));

    private bool Note()
    {
        if (_noted) return true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(journal)!);
            File.WriteAllText(journal, "Dockhaven changes the mouse pointer. This file goes when it is put back.");
            return _noted = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("The pointer is left as it is, the way back could not be noted: " + ex.Message);
            return false;
        }
    }

    private static bool Forget(string journal)
    {
        try { File.Delete(journal); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Write("Pointer note: " + ex.Message); return false; }
    }

    internal sealed class Win32 : ISystem
    {
        /// <summary>The system pointers: arrow, text, wait, cross, up, the four resize ones, move, no, hand, starting and help.</summary>
        internal static readonly uint[] Ids = [32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651];

        public void Hide()
        {
            foreach (var id in Ids) Set(Blank(), id);
        }

        public void Enlarge(int times)
        {
            var chosen = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Cursors", "CursorBaseSize", 32) as int? ?? 32;
            var size = Size(chosen, GetSystemMetrics(13 /* SM_CXCURSOR */), times);
            foreach (var id in Ids) Set(Copy(id, size), id);
        }

        public bool Reload()
        {
            if (SystemParametersInfoW(0x0057 /* SPI_SETCURSORS */, 0, 0, 0)) return true;
            AppLog.Write($"Windows did not reload the pointers (error {Marshal.GetLastWin32Error()}).");
            return false;
        }

        internal static nint Copy(uint id, int size) => CopyImage(LoadCursorW(0, (nint)id), 2 /* IMAGE_CURSOR */, size, size, 0x4000 /* LR_COPYFROMRESOURCE */);

        internal static nint Blank()
        {
            var keep = new byte[32 * 4];
            Array.Fill(keep, (byte)0xFF);
            return CreateCursor(0, 0, 0, 32, 32, keep, new byte[32 * 4]);
        }

        // SetSystemCursor takes the picture over and destroys it; one it refuses is ours to destroy.
        private static void Set(nint cursor, uint id)
        {
            if (cursor != 0 && !SetSystemCursor(cursor, id)) DestroyCursor(cursor);
        }

        [DllImport("user32.dll")] private static extern nint LoadCursorW(nint instance, nint name);
        [DllImport("user32.dll")] private static extern nint CopyImage(nint image, uint type, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern nint CreateCursor(nint instance, int hotX, int hotY, int width, int height, byte[] andPlane, byte[] xorPlane);
        [DllImport("user32.dll")] private static extern bool DestroyCursor(nint cursor);
        [DllImport("user32.dll")] private static extern bool SetSystemCursor(nint cursor, uint id);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfoW(uint action, uint parameter, nint value, uint flags);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    }
}
