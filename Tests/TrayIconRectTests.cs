using System.Runtime.InteropServices;
using System.Windows.Interop;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Shell_NotifyIconGetRect against the dock's stand-in taskbar (TrayIconRect, TrayHost).</summary>
public sealed class TrayIconRectTests
{
    private const int Magic = 0x34753423;

    // ---- The block shell32 sends ----

    // Both were read from a real Shell_NotifyIconGetRect call (window as given, id 7, no GUID): the block is the
    // same from a 64 bit and from a 32 bit caller.
    [Theory]
    [InlineData("233475340200000020000000 00000000 F6032500 07000000 00000000000000000000000000000000", 2u, 0x2503F6)] // 64 bit, size
    [InlineData("233475340100000020000000 00000000 F6032C00 07000000 00000000000000000000000000000000", 1u, 0x2C03F6)] // 32 bit, corner
    public void TheCapturedBlocksAreRead(string hex, uint message, int window)
    {
        var request = Read(Convert.FromHexString(hex.Replace(" ", "")));
        Assert.Equal(new TrayIconRect.Request(message, window, 7, null), request);
    }

    [Fact]
    public void AGuidIsReadAndAHighWindowHandleStaysAsTheIconsStoreIt()
    {
        var guid = new Guid("00112233-4455-6677-8899-aabbccddeeff");
        var request = Read(Question(2, unchecked((int)0x8001_0002), 0, guid));
        Assert.Equal(new TrayIconRect.Request(2, unchecked((nint)0x8001_0002u), 0, guid), request);
    }

    [Fact]
    public void OtherBlocksAreLeftToExplorer()
    {
        var good = Question(1, 5, 7);
        Assert.Null(Read(good[..39]));
        Assert.Null(Read(Question(3, 5, 7)));
        Assert.Null(Read(Question(0, 5, 7)));
        good[0] ^= 1;
        Assert.Null(Read(good));
        Assert.Null(TrayIconRect.Read(0, 40));
    }

    // ---- The answers ----

    [Theory]
    [InlineData(96u, 22)]
    [InlineData(120u, 28)]
    [InlineData(144u, 33)]
    [InlineData(192u, 44)]
    public void TheSizeGrowsWithTheScaling(uint dpi, int side) =>
        Assert.Equal((side, side), Words(TrayIconRect.Answer(2, 500, 600, dpi)));

    [Theory]
    [InlineData(500, 600, 489, 589)]
    [InlineData(-1900, -40, -1911, -51)] // a display left of and above the main one
    [InlineData(5, 1000, -6, 989)]
    [InlineData(11, 11, 0, 0)]
    public void TheCornerPutsTheBoxAroundTheClick(int x, int y, int left, int top) =>
        Assert.Equal((left, top), Words(TrayIconRect.Answer(1, x, y, 96)));

    // ---- Which icon is meant ----

    [Fact]
    public void OnlyShownAndClickedIconsAreAnswered() => Sta.Run(() =>
    {
        using var app = new HwndSource(new HwndSourceParameters("tray app") { ParentWindow = -3 /* message-only: nothing shows */ });
        var window = (int)app.Handle;
        var guid = Guid.NewGuid();
        var host = new TrayHost(); // no window: only its list of icons is used
        Add(host, window, 7);
        Add(host, window, 8, guid);

        Assert.Null(Ask(host, Question(2, window, 7))); // never clicked: Explorer says, as before
        host.Find(window, 7, null)!.ClickedAt = (300, 400);
        host.Find(0, 0, guid)!.ClickedAt = (-200, 50);

        var dpi = Displays.DpiAt(300, 400);
        Assert.Equal(TrayIconRect.Answer(2, 300, 400, dpi), Ask(host, Question(2, window, 7)));
        Assert.Equal(TrayIconRect.Answer(1, 300, 400, dpi), Ask(host, Question(1, window, 7)));
        Assert.Equal(TrayIconRect.Answer(1, -200, 50, Displays.DpiAt(-200, 50)), Ask(host, Question(1, 0, 0, guid)));

        Assert.Null(Ask(host, Question(2, window, 9)));                 // unknown id
        Assert.Null(Ask(host, Question(2, window + 2, 7)));             // unknown window
        Assert.Null(Ask(host, Question(2, window, 8)));                 // a GUID icon is not found by window and id
        Assert.Null(Ask(host, Question(2, window, 7, Guid.NewGuid()))); // a GUID wins over window and id

        host.Find(window, 7, null)!.Hidden = true;
        Assert.Null(Ask(host, Question(2, window, 7)));
    });

    [Fact]
    public void AClickKeepsWhereItWas() => Sta.Run(() =>
    {
        using var app = new HwndSource(new HwndSourceParameters("tray app") { ParentWindow = -3 /* message-only: nothing shows */ });
        var icon = new TrayIcon(app.Handle, 7, null) { CallbackMessage = 0x8000 };
        var known = GetCursorPos(out var before); // fails on a locked PC
        TrayHost.Click(icon); // posts to this test's own window
        Assert.Equal(known, icon.ClickedAt is not null);
        if (known && GetCursorPos(out var after) && before == after) Assert.Equal((before.X, before.Y), icon.ClickedAt);
    });

    // ---- Windows itself ----

    /// <summary>
    /// The whole way through shell32: Shell_NotifyIcon and Shell_NotifyIconGetRect against a running TrayHost.
    /// It runs on a desktop of its own, where the host is the only taskbar, so the real one and the real dock see nothing.
    /// </summary>
    [Fact]
    public void WindowsReadsTheRectangleBack()
    {
        var desktop = CreateDesktop($"dockhaven-test-{Environment.ProcessId}", 0, 0, 0, 0x10000000 /* GENERIC_ALL */, 0);
        Assert.NotEqual(0, desktop);
        try
        {
            // A plain thread, not Sta.Run: a new STA thread can own a COM window, and then it may not change desktops.
            OnNewThread(() =>
            {
                // Nothing may be created unless this thread really is away from the real desktop.
                Assert.True(SetThreadDesktop(desktop));
                Assert.Equal(0, FindWindowEx(0, 0, "Shell_TrayWnd", null));
                TrayHost.Shared.Start();
                try
                {
                    Assert.True(TrayHost.Shared.IsRunning);
                    var app = CreateWindowEx(0, "Static", "tray app", 0, 0, 0, 0, 0, 0, 0, 0, 0); // goes with the thread
                    var guid = Guid.NewGuid();
                    var plain = Data(app, 7);
                    var named = Data(app, 8, guid);
                    Assert.True(Shell_NotifyIcon(0 /* NIM_ADD */, ref plain));
                    Assert.True(Shell_NotifyIcon(0, ref named));

                    Assert.True(Rect(app, 7).Result < 0); // not clicked yet
                    TrayHost.Shared.Find(app, 7, null)!.ClickedAt = (-1900, -40);
                    TrayHost.Shared.Find(0, 0, guid)!.ClickedAt = (11, 11);

                    var side = Words(TrayIconRect.Answer(2, -1900, -40, Displays.DpiAt(-1900, -40))).Item1;
                    var (result, at) = Rect(app, 7);
                    Assert.Equal(0, result);
                    Assert.Equal((-1900 - side / 2, -40 - side / 2), (at.Left, at.Top));
                    Assert.Equal((side, side), (at.Right - at.Left, at.Bottom - at.Top));

                    var byGuid = Rect(0, 0, guid);
                    side = Words(TrayIconRect.Answer(2, 11, 11, Displays.DpiAt(11, 11))).Item1;
                    Assert.Equal(0, byGuid.Result);
                    Assert.Equal((11 - side / 2, side), (byGuid.At.Left, byGuid.At.Right - byGuid.At.Left));

                    Assert.True(Rect(app, 9).Result < 0); // unknown: passed to Explorer, and there is none here
                    plain.uFlags = 0x8; // NIF_STATE
                    plain.dwState = plain.dwStateMask = 1; // NIS_HIDDEN
                    Assert.True(Shell_NotifyIcon(1 /* NIM_MODIFY */, ref plain));
                    Assert.True(Rect(app, 7).Result < 0);

                    // The window class keeps the first procedure for good, so a second start must not let go of it: a message
                    // to a collected delegate ends the whole dock.
                    var procedure = typeof(TrayHost).GetField("_proc", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                    var first = procedure.GetValue(TrayHost.Shared);
                    TrayHost.Shared.Stop();
                    TrayHost.Shared.Start();
                    Assert.True(TrayHost.Shared.IsRunning);
                    Assert.Same(first, procedure.GetValue(TrayHost.Shared));
                }
                finally { TrayHost.Shared.Stop(); }
            });
        }
        finally { CloseDesktop(desktop); }
    }

    // ---- Helpers ----

    private static void OnNewThread(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    /// <summary>The 40 bytes of a question: magic, message, 32, padding, window, id, GUID.</summary>
    private static byte[] Question(int message, int window, int id, Guid guid = default)
    {
        var block = new byte[40];
        int[] words = [Magic, message, 32, 0, window, id];
        Buffer.BlockCopy(words, 0, block, 0, 24);
        guid.TryWriteBytes(block.AsSpan(24));
        return block;
    }

    private static T With<T>(byte[] block, Func<nint, int, T> use)
    {
        var memory = Marshal.AllocHGlobal(block.Length);
        try
        {
            Marshal.Copy(block, 0, memory, block.Length);
            return use(memory, block.Length);
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private static TrayIconRect.Request? Read(byte[] block) => With(block, TrayIconRect.Read);
    private static nint? Ask(TrayHost host, byte[] block) => With(block, host.Locate);

    /// <summary>A NIM_ADD as it travels between processes: magic, command, NOTIFYICONDATA with 32 bit handles.</summary>
    private static void Add(TrayHost host, int window, int id, Guid? guid = null)
    {
        var block = new byte[8 + 956];
        int[] words = [Magic, 0, 956, window, id, guid is null ? 0 : 0x20 /* NIF_GUID */];
        Buffer.BlockCopy(words, 0, block, 0, 24);
        guid?.TryWriteBytes(block.AsSpan(8 + 936));
        Assert.True(With(block, host.Take));
    }

    /// <summary>The two 16 bit words of an answer, signed, as shell32 reads them.</summary>
    private static (int, int) Words(nint answer) => ((short)(long)answer, (short)((long)answer >> 16));

    private static (int Result, Native At) Rect(nint window, uint id, Guid guid = default)
    {
        var icon = new Identifier { cbSize = Marshal.SizeOf<Identifier>(), hWnd = window, uID = id, guidItem = guid };
        var result = Shell_NotifyIconGetRect(ref icon, out var at);
        return (result, at);
    }

    private static NotifyData Data(nint window, uint id, Guid? guid = null) => new()
    {
        cbSize = Marshal.SizeOf<NotifyData>(), hWnd = window, uID = id, uCallbackMessage = 0x8000,
        uFlags = 0x1u /* NIF_MESSAGE */ | (guid is null ? 0 : 0x20u), guidItem = guid ?? Guid.Empty, szTip = "", szInfo = "", szInfoTitle = "",
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public int cbSize;
        public nint hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Identifier { public int cbSize; public nint hWnd; public uint uID; public Guid guidItem; }
    [StructLayout(LayoutKind.Sequential)] private struct Native { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private record struct Cursor(int X, int Y);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")] private static extern bool Shell_NotifyIcon(uint message, ref NotifyData data);
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref Identifier identifier, out Native iconLocation);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Cursor point);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateDesktop(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32.dll")] private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string className, string? windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
}
