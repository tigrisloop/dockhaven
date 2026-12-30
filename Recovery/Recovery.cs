using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Text;
using System.Globalization;

internal static class Recovery
{
    static bool Arabic
    {
        get
        {
            var path = Path.Combine(DataDir, "settings.json");
            if (File.Exists(path) && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(path), "\\\"Arabic\\\"\\s*:\\s*true", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        }
    }
    static string T(string english, string arabic) { return Arabic ? arabic : english; }
    static string DataDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockhaven"); } }
    [STAThread] static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--check") { SelfCheck(); return 0; }
            if (args.Length == 1 && args[0] == "--restore-taskbar") // used by the uninstaller: no window
            {
                if (AnotherCopyIsRunning()) return 0;
                using (var guard = StopDock()) RestoreDesktop();
                return 0;
            }
            var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dockhaven.exe");
            var old = exe + ".old";
            using (var dialog = new Form { Text = "Dockhaven Recovery", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                StartPosition = FormStartPosition.CenterScreen, RightToLeft = Arabic ? RightToLeft.Yes : RightToLeft.No, RightToLeftLayout = Arabic })
            using (var panel = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(12), FlowDirection = FlowDirection.TopDown })
            {
                dialog.Controls.Add(panel);
                var restore = new Button { Text = T("Close Dockhaven and restore Windows taskbar", "إغلاق الشريط واستعادة شريط مهام ويندوز"), AutoSize = true, DialogResult = DialogResult.OK };
                var rollback = new Button { Text = T("Restore previous Dockhaven version", "استعادة الإصدار السابق"), AutoSize = true, Enabled = File.Exists(old), DialogResult = DialogResult.Retry };
                panel.Controls.Add(restore);
                panel.Controls.Add(rollback);
                var choice = dialog.ShowDialog();
                if (choice != DialogResult.OK && choice != DialogResult.Retry) return 0;
                if (choice == DialogResult.Retry && FileVersionInfo.GetVersionInfo(old).ProductName != "Dockhaven")
                    throw new InvalidDataException(T("The backup is not a Dockhaven executable.", "ملف النسخة الاحتياطية غير صالح."));
                using (var guard = StopDock())
                {
                    RestoreDesktop();
                    if (choice == DialogResult.Retry) Swap(exe, old);
                }
                if (choice == DialogResult.Retry) Process.Start(exe);
            }
            return 0;
        }
        catch (Exception error)
        {
            if (args.Length == 0) MessageBox.Show(error.Message, "Dockhaven Recovery", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    static bool AnotherCopyIsRunning()
    {
        var installed = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dockhaven.exe");
        int session;
        using (var current = Process.GetCurrentProcess()) session = current.SessionId;
        var other = false;
        foreach (var process in Process.GetProcessesByName("Dockhaven"))
        {
            using (process)
            {
                try
                {
                    if (process.SessionId == session)
                        other |= !string.Equals(process.MainModule.FileName, installed, StringComparison.OrdinalIgnoreCase);
                }
                catch (System.ComponentModel.Win32Exception) { other = true; }
                catch (InvalidOperationException) { } // the process exited
            }
        }
        return other;
    }

    static Mutex StopDock() { return StopDock(@"Local\Dockhaven", Path.Combine(DataDir, PointerNote)); }

    // The name and the note are given so that a test can stand in for a dock: it never asks the real one to exit.
    static Mutex StopDock(string name, string note)
    {
        // A hung dock is not ended by this: the pointer it hid or enlarged comes back first, or there is nothing to click with.
        // The note stays: a dock still running can change the pointer again, so RestorePointer reloads once more when it has ended.
        if (File.Exists(note)) ReloadPointer();
        for (int attempt = 0; attempt < 50; attempt++)
        {
            bool created;
            var guard = new Mutex(false, name, out created);
            if (created) return guard;
            guard.Dispose();
            if (attempt == 0)
                try { using (var stop = EventWaitHandle.OpenExisting(name + ".Recovery.Exit")) stop.Set(); }
                catch (WaitHandleCannotBeOpenedException) { break; }
            Thread.Sleep(100);
        }
        throw new InvalidOperationException(T("Exit the running Dockhaven from its menu, then retry recovery.", "أغلق الشريط من قائمته ثم أعد محاولة الاستعادة."));
    }

    static void Swap(string exe, string old)
    {
        if (File.Exists(exe)) File.Replace(old, exe, exe + ".replaced");
        else File.Move(old, exe);
    }

    [StructLayout(LayoutKind.Sequential)] struct Bar { public uint size; public IntPtr hwnd; public uint message, edge; public int l,t,r,b; public IntPtr param; }
    delegate bool Callback(IntPtr hwnd, IntPtr arg);
    [DllImport("user32")] static extern bool EnumWindows(Callback cb, IntPtr arg);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder text, int size);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr hwnd,int mode);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("shell32")] static extern UIntPtr SHAppBarMessage(uint msg, ref Bar data);

    static bool ExplorerBars(bool show)
    {
        bool primary = false;
        EnumWindows(delegate(IntPtr hwnd, IntPtr arg) {
            var name = new StringBuilder(80);
            GetClassName(hwnd,name,name.Capacity);
            string cls = name.ToString();
            if (cls != "Shell_TrayWnd" && cls != "Shell_SecondaryTrayWnd") return true;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            try { using (var p = Process.GetProcessById((int)pid)) if (!p.ProcessName.Equals("explorer",StringComparison.OrdinalIgnoreCase)) return true; }
            catch (ArgumentException) { return true; }
            if (show) ShowWindow(hwnd, 4);
            if (cls == "Shell_TrayWnd" && (!show || IsWindowVisible(hwnd))) primary = true;
            return true;
        }, IntPtr.Zero);
        return primary;
    }

    static void RestoreTaskbar()
    {
        var journal = Path.Combine(DataDir, "taskbar-state.txt");
        if (!ExplorerBars(true)) throw new InvalidOperationException(T("Windows Explorer taskbar was unavailable.", "تعذّر الوصول إلى شريط مهام ويندوز."));
        if (!File.Exists(journal)) return;
        uint state;
        if (!uint.TryParse(File.ReadAllText(journal).Trim(), out state) || state > 3) throw new InvalidDataException(T("The saved taskbar state is invalid.", "حالة شريط المهام المحفوظة غير صالحة."));
        var data = new Bar { size = (uint)Marshal.SizeOf(typeof(Bar)), param = new IntPtr(state) };
        SHAppBarMessage(10, ref data);
        if ((SHAppBarMessage(4, ref data).ToUInt64() & 3) != state) throw new IOException(T("Windows could not restore the saved taskbar settings.", "تعذّرت استعادة إعدادات شريط المهام."));
        File.Delete(journal);
    }

    // The mouse tools hide or enlarge the pointer for every program; Services/CursorControl.cs leaves this note before it does.
    const string PointerNote = "pointer-changed.txt";
    static Func<bool> ReloadPointer = ReloadSystemPointer; // a test puts its own here
    static bool ReloadSystemPointer() { return SystemParametersInfo(0x0057, 0, IntPtr.Zero, 0); } // SPI_SETCURSORS
    static void RestorePointer(string note)
    {
        try { if (File.Exists(note) && ReloadPointer()) File.Delete(note); }
        catch (IOException) { } // the taskbar is still to be restored
        catch (UnauthorizedAccessException) { }
    }
    [DllImport("user32", EntryPoint = "SystemParametersInfoW")] static extern bool SystemParametersInfo(uint action, uint parameter, IntPtr value, uint flags);

    // The pointer first, it costs nothing. Then the taskbar: it must come back whatever another program's window does.
    static void RestoreDesktop()
    {
        RestorePointer(Path.Combine(DataDir, PointerNote));
        try { RestoreTaskbar(); }
        finally
        {
            RestoreWindows(Path.Combine(DataDir, "window-places.txt"));
            RestoreLooks(Path.Combine(DataDir, "window-looks.txt"));
        }
    }

    // The windows a per-app rule made see-through or keeps on top, as Services/WindowOpacity.cs writes them, one per line: handle,
    // program start, what was changed (1 see-through, 2 on top). Neither was so before.
    static void RestoreLooks(string journal)
    {
        try
        {
            if (!File.Exists(journal)) return;
            var left = new System.Collections.Generic.List<string>();
            var watch = Stopwatch.StartNew(); // as for the places
            foreach (var line in File.ReadAllLines(journal))
                if (watch.ElapsedMilliseconds >= 1500 || !PutLookBack(line)) left.Add(line);
            if (left.Count == 0) File.Delete(journal); else File.WriteAllLines(journal, left.ToArray());
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // False: the window is there but cannot be changed now, so its line is kept.
    static bool PutLookBack(string line)
    {
        var parts = line.Split(' ');
        long handle, started;
        int changed;
        if (parts.Length != 3 || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out handle)
            || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out started)
            || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out changed)
            || started <= 0 || changed < 1 || changed > 3) return true;
        var window = new IntPtr(handle);
        if (!IsWindow(window) || StartOf(window) != started) return true; // gone, or the handle is another window's now
        if (IsHungAppWindow(window) || !Answers(window)) return false;
        if ((changed & 1) != 0)
        {
            var style = GetWindowLong(window, -20);
            if ((style & 0x80000) != 0)
            {
                // The style write waits for the program, which can stall inside it: it is made on a thread of its own.
                var write = new Thread(delegate()
                {
                    SetLayeredWindowAttributes(window, 0, 255, 2);
                    SetWindowLong(window, -20, style & ~0x80000);
                    RedrawWindow(window, IntPtr.Zero, IntPtr.Zero, 0x485); // invalidate, erase, frame, all children
                }) { IsBackground = true };
                write.Start();
                if (!write.Join(200) || (GetWindowLong(window, -20) & 0x80000) != 0) return false;
            }
        }
        if ((changed & 2) == 0) return true;
        // Not topmost any more; posted (0x4000), and neither moved, sized nor activated.
        if (!SetWindowPos(window, new IntPtr(-2), 0, 0, 0, 0, 0x4013)) return false;
        // Only the window says whether it has done it: a program may keep itself on top, and then the line is kept. While such a
        // program answers the change the setting is off for a moment, so it is read a little later and not at once.
        Thread.Sleep(100);
        return Answers(window) && (GetWindowLong(window, -20) & 0x8) == 0;
    }

    // The windows Dockhaven moved, as Services/WindowMover.cs writes them, one per line: handle, program start, movers, last mover,
    // maximized, then the window rectangle and the restore rectangle (x y width height each), and in most lines the two
    // rectangles the move left the window with.
    static void RestoreWindows(string journal)
    {
        try
        {
            if (!File.Exists(journal)) return;
            var left = new System.Collections.Generic.List<string>();
            var previous = SetThreadDpiAwarenessContext(new IntPtr(-4)); // the saved places are in real pixels
            try
            {
                var watch = Stopwatch.StartNew(); // programs that do not answer cost time: after 1.5 seconds the rest is kept for later
                foreach (var line in File.ReadAllLines(journal))
                    if (watch.ElapsedMilliseconds >= 1500 || !PutWindowBack(line)) left.Add(line);
            }
            finally { SetThreadDpiAwarenessContext(previous); }
            if (left.Count == 0) File.Delete(journal); else File.WriteAllLines(journal, left.ToArray());
        }
        catch (IOException) { } // the taskbar is still to be restored
        catch (UnauthorizedAccessException) { }
    }

    static Func<int[][]> WorkAreas = ReadWorkAreas; // left, top, right, bottom of each display, the primary one first; a test puts its own here
    static int[][] ReadWorkAreas()
    {
        var areas = new System.Collections.Generic.List<int[]>();
        MonitorCallback each = delegate(IntPtr monitor, IntPtr dc, IntPtr rectangle, IntPtr data)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (GetMonitorInfo(monitor, ref info) && info.WorkRight > info.WorkLeft && info.WorkBottom > info.WorkTop)
                areas.Insert((info.Flags & 1) != 0 ? 0 : areas.Count, new[] { info.WorkLeft, info.WorkTop, info.WorkRight, info.WorkBottom });
            return true;
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, each, IntPtr.Zero);
        return areas.ToArray();
    }

    // The same rule as the dock's (WindowPlacement.VisibleOn and Fit): a place that no display shows any more goes to the middle of
    // the primary one.
    static void OnADisplay(ref int x, ref int y, ref int width, ref int height)
    {
        var areas = WorkAreas();
        if (areas.Length == 0) return;
        foreach (var area in areas)
            if (Math.Min(x + width, area[2]) - Math.Max(x, area[0]) >= 48 && Math.Min(y + height, area[3]) - Math.Max(y, area[1]) >= 32) return;
        var first = areas[0];
        width = Math.Max(1, Math.Min(width, first[2] - first[0]));
        height = Math.Max(1, Math.Min(height, first[3] - first[1]));
        x = first[0] + (first[2] - first[0] - width) / 2;
        y = first[1] + (first[3] - first[1] - height) / 2;
    }

    // The restore rectangle is in workspace coordinates, which count from the top left of the work area of its display (tool windows
    // keep screen pixels); the journal holds screen pixels. The same rule as the dock's (NativeWindows.BetweenScreenAndWorkspace).
    static Func<int, int, int, int, int[]> WorkOffset = ReadWorkOffset; // x and y at a rectangle; a test puts its own here
    static int[] ReadWorkOffset(int left, int top, int right, int bottom)
    {
        var area = new Box { Left = left, Top = top, Right = right, Bottom = bottom };
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        return GetMonitorInfo(MonitorFromRect(ref area, 2), ref info)
            ? new[] { info.WorkLeft - info.Left, info.WorkTop - info.Top } : new[] { 0, 0 };
    }

    static int[] Offset(IntPtr window, int left, int top, int right, int bottom)
    {
        return (GetWindowLong(window, -20) & 0x80) != 0 ? new[] { 0, 0 } : WorkOffset(left, top, right, bottom);
    }

    // The person has moved, sized or maximized the window since the dock moved it. Show desktop's parked ones cannot be told.
    static bool ChangedSince(IntPtr window, long[] v, bool minimized)
    {
        Box now;
        var place = new Placement { Length = Marshal.SizeOf(typeof(Placement)) };
        if (!GetWindowRect(window, out now) || !GetWindowPlacement(window, ref place) || !minimized && now.Left <= -30000) return false;
        if (IsZoomed(window) || minimized && (place.Flags & 2) != 0) return true;
        if (!minimized) return !Near(v, 13, now.Left, now.Top, now.Right, now.Bottom);
        var offset = Offset(window, place.Left, place.Top, place.Right, place.Bottom);
        return !Near(v, 17, place.Left + offset[0], place.Top + offset[1], place.Right + offset[0], place.Bottom + offset[1]);
    }

    // A tiled window the person has maximized since stays maximized and gets its old restore rectangle, as in the dock.
    static bool MaximizedSinceTiled(IntPtr window, long[] v)
    {
        var place = new Placement { Length = Marshal.SizeOf(typeof(Placement)) };
        // Also one minimized since, which comes back maximized (WPF_RESTORETOMAXIMIZED).
        if (!GetWindowPlacement(window, ref place) || !IsZoomed(window) && !(IsIconic(window) && (place.Flags & 2) != 0)) return false;
        var offset = Offset(window, place.Left, place.Top, place.Right, place.Bottom);
        return KeepsMaximized(true, v, place.Left + offset[0], place.Top + offset[1], place.Right + offset[0], place.Bottom + offset[1]);
    }

    static bool KeepsMaximized(bool zoomed, long[] v, int left, int top, int right, int bottom)
    {
        return zoomed && v[3] == 2 /* MoveSource.Tiling */ && (v.Length != 21 || Near(v, 17, left, top, right, bottom));
    }

    static bool Near(long[] v, int at, int left, int top, int right, int bottom)
    {
        return Math.Abs(left - v[at]) <= 1 && Math.Abs(top - v[at + 1]) <= 1
            && Math.Abs(right - left - v[at + 2]) <= 2 && Math.Abs(bottom - top - v[at + 3]) <= 2;
    }

    // A program that stopped answering a moment ago is not yet called hung by Windows, so it is asked.
    static bool Answers(IntPtr window)
    {
        IntPtr result;
        return SendMessageTimeout(window, 0, IntPtr.Zero, IntPtr.Zero, 2, 200, out result) != IntPtr.Zero;
    }

    static bool CanRestoreTile(bool elevated, bool dragged, bool coversDisplay, int style)
    {
        const int Caption = 0x00C00000;
        return !elevated && !dragged && (!coversDisplay || (style & Caption) == Caption);
    }

    static bool TileCanGoBack(IntPtr window)
    {
        uint pid;
        GetWindowThreadProcessId(window, out pid);
        // Same access test as NativeWindowTracker.IsElevated.
        var query = OpenProcess(0x0400 /* PROCESS_QUERY_INFORMATION */, false, pid);
        if (query != IntPtr.Zero) CloseHandle(query);
        var gui = new GuiThread { Size = Marshal.SizeOf(typeof(GuiThread)) };
        bool dragged = GetGUIThreadInfo(0, ref gui) && (gui.Flags & 2 /* GUI_INMOVESIZE */) != 0;
        return CanRestoreTile(query == IntPtr.Zero, dragged, CoversMonitor(window), GetWindowLong(window, -16 /* GWL_STYLE */));
    }

    static bool CoversMonitor(IntPtr window)
    {
        Box bounds;
        if (IsIconic(window) || DwmGetWindowAttribute(window, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */,
            out bounds, Marshal.SizeOf(typeof(Box))) != 0 && !GetWindowRect(window, out bounds)) return false;
        var monitor = MonitorFromRect(ref bounds, 0 /* MONITOR_DEFAULTTONULL */);
        var area = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref area)
            && bounds.Left <= area.Left && bounds.Top <= area.Top && bounds.Right >= area.Right && bounds.Bottom >= area.Bottom
            && (area.Left == area.WorkLeft && area.Top == area.WorkTop && area.Right == area.WorkRight && area.Bottom == area.WorkBottom
                || bounds.Left != area.WorkLeft || bounds.Top != area.WorkTop || bounds.Right != area.WorkRight || bounds.Bottom != area.WorkBottom);
    }

    // A record that cannot be true changes nothing. A start time of 0 is what a failed look-up reads. Every number of a place is
    // far inside what Windows takes, so no cast or sum of them can wrap, and only a window rectangle must have a size.
    static bool CanBeTrue(long[] v)
    {
        if (v[1] <= 0 || v[4] < 0 || v[4] > 1) return false;
        // v[2] has a bit for each mover (MoveSource of Services/WindowMover.cs, seven of them) and v[3] is the last one, one of
        // those. A tiled window with another last mover would get past the tiling guard.
        if (v[3] < 0 || v[3] > 6 || v[2] < 0 || v[2] > 127 || (v[2] & (1L << (int)v[3])) == 0) return false;
        for (var at = 5; at < v.Length; at += 4)
        {
            if (v[at] < -Farthest || v[at] > Farthest || v[at + 1] < -Farthest || v[at + 1] > Farthest || v[at + 2] < 0 || v[at + 2] > Farthest
                || v[at + 3] < 0 || v[at + 3] > Farthest) return false;
        }
        return v[7] > 0 && v[8] > 0;
    }
    const long Farthest = 1000000; // pixels; a desktop of Windows ends long before

    // False: the window is there but cannot be moved now, so its line is kept.
    static bool PutWindowBack(string line)
    {
        var parts = line.Split(' ');
        var v = new long[parts.Length];
        if (v.Length != 13 && v.Length != 21) return true;
        for (var i = 0; i < v.Length; i++)
            if (!long.TryParse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v[i])) return true;
        if (!CanBeTrue(v)) return true;
        var window = new IntPtr(v[0]);
        if (!IsWindow(window) || StartOf(window) != v[1]) return true; // gone, or the handle is another window's now
        if (!IsWindowVisible(window) || IsHungAppWindow(window) || v[3] == 2 /* MoveSource.Tiling */ && !TileCanGoBack(window)
            || !Answers(window)) return false;
        var maximized = v[4] == 1;
        var minimized = IsIconic(window);
        Box was;
        var before = new Placement { Length = Marshal.SizeOf(typeof(Placement)) };
        if (!GetWindowRect(window, out was) || !GetWindowPlacement(window, ref before)) return false;
        if (MaximizedSinceTiled(window, v)) maximized = true;
        else if (v.Length == 21 && ChangedSince(window, v, minimized)) return true;
        if (maximized || minimized || IsZoomed(window))
        {
            int left = (int)v[9], top = (int)v[10], right = (int)(v[9] + v[11]), bottom = (int)(v[10] + v[12]);
            var offset = Offset(window, left, top, right, bottom);
            var place = new Placement
            {
                Length = Marshal.SizeOf(typeof(Placement)), Flags = (minimized && maximized ? 2 : 0) | 4, Show = minimized ? 7 : maximized ? 3 : 4,
                Left = left - offset[0], Top = top - offset[1], Right = right - offset[0], Bottom = bottom - offset[1]
            };
            if (!SetWindowPlacement(window, ref place)) return false;
            if (minimized) return Shown(delegate
            {
                var now = new Placement { Length = Marshal.SizeOf(typeof(Placement)) };
                return GetWindowPlacement(window, ref now) && (!maximized || (now.Flags & 2) != 0)
                    && Went(RestoreRectangle(now), RestoreRectangle(place), RestoreRectangle(before));
            });
            if (maximized) return Shown(delegate { return IsZoomed(window); });
        }
        int x = (int)v[5], y = (int)v[6], width = (int)v[7], height = (int)v[8];
        OnADisplay(ref x, ref y, ref width, ref height);
        // Posted to the window (0x4000), so nothing waits for its program. Twice: a window that crosses to a display with another
        // scale resizes itself on the way.
        if (!SetWindowPos(window, IntPtr.Zero, x, y, width, height, 0x4014)
            || !SetWindowPos(window, IntPtr.Zero, x, y, width, height, 0x4014)) return false;
        return Shown(delegate
        {
            Box now;
            return GetWindowRect(window, out now)
                && Went(now, new Box { Left = x, Top = y, Right = x + width, Bottom = y + height }, was);
        });
    }

    // Queued is not done: a program may reject it. Only the window shows it, so it is looked at for a short time; else the line stays.
    static bool Shown(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.ElapsedMilliseconds >= 200) return false;
            Thread.Sleep(10);
        }
        return true;
    }

    // The place asked for, or one the program chose instead of where it was. The same rule as the dock's (WindowMover.SeenBack).
    static bool Went(Box now, Box asked, Box was) { return Same(now, asked) || !Same(now, was); }

    static bool Same(Box a, Box b)
    {
        return Near(new long[] { b.Left, b.Top, (long)b.Right - b.Left, (long)b.Bottom - b.Top }, 0, a.Left, a.Top, a.Right, a.Bottom);
    }

    static Box RestoreRectangle(Placement p) { return new Box { Left = p.Left, Top = p.Top, Right = p.Right, Bottom = p.Bottom }; }

    static Func<IntPtr, long> StartOf = Started; // a test puts its own here
    static long Started(IntPtr window)
    {
        uint pid;
        GetWindowThreadProcessId(window, out pid);
        var process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return 0;
        long created, exited, kernel, user;
        try { return GetProcessTimes(process, out created, out exited, out kernel, out user) ? created : 0; }
        finally { CloseHandle(process); }
    }

    [StructLayout(LayoutKind.Sequential)] struct Placement { public int Length, Flags, Show, MinX, MinY, MaxX, MaxY, Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct GuiThread
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Box CaretRect;
    }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo
    {
        public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
    }
    delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rectangle, IntPtr data);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
    [DllImport("user32", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd, out Box rectangle);
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThread info);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Box value, int size);
    [DllImport("user32")] static extern IntPtr MonitorFromRect(ref Box rectangle, uint flags);
    [DllImport("user32", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32")] static extern bool RedrawWindow(IntPtr hwnd, IntPtr rectangle, IntPtr region, uint flags);
    [DllImport("user32")] static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32", EntryPoint = "SendMessageTimeoutW")]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr w, IntPtr l, uint flags, uint milliseconds, out IntPtr result);
    [DllImport("user32")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32")] static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement placement);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("kernel32")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32")] static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);

    static void SelfCheck()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Dockhaven-rollback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string exe = Path.Combine(dir, "test.exe"), old = exe + ".old";
        try
        {
            File.WriteAllText(exe,"new");
            File.WriteAllText(old,"previous");
            Swap(exe, old);
            if (File.ReadAllText(exe) != "previous" || File.ReadAllText(exe + ".replaced") != "new" || File.Exists(old) || !ExplorerBars(false)) throw new IOException();
        }
        finally { File.Delete(exe); File.Delete(old); File.Delete(exe + ".replaced"); Directory.Delete(dir); }
    }
}
