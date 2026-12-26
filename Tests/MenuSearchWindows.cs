using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Dockhaven.Tests;

/// <summary>
/// A window of the test's own, on its own thread, that writes down what it is told. With <paramref name="visible"/> it is shown
/// far off the screen and never takes the focus, so that UI Automation sees its controls.
/// </summary>
internal class TestTarget : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _release = new();
    private Dispatcher _dispatcher = null!;
    private HwndSource _source = null!;

    internal ConcurrentQueue<string> Log { get; } = new();
    internal nint Handle { get; private set; }

    internal TestTarget(bool visible = false, Action<TestTarget>? build = null)
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            _source = new HwndSource(new HwndSourceParameters("menu test")
            {
                WindowStyle = 0x00CF0000 | (visible ? 0x10000000 : 0),
                ExtendedWindowStyle = 0x08000000 | 0x80 /* no activate, no taskbar button */,
                PositionX = -30000, PositionY = -30000, Width = 400, Height = 300
            });
            _source.AddHook(Hook);
            Handle = _source.Handle;
            build?.Invoke(this);
            ready.Set();
            Dispatcher.Run();
            _source.Dispose();
        }) { IsBackground = true };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    internal void Do(Action action) => _dispatcher.Invoke(action);

    /// <summary>Stops answering messages, as a hung program does, until the window is closed.</summary>
    internal void Freeze()
    {
        using var frozen = new ManualResetEventSlim();
        _dispatcher.BeginInvoke(() =>
        {
            frozen.Set();
            while (!_release.IsSet) Thread.Sleep(20);   // unlike a wait, Sleep delivers no sent messages
        });
        frozen.Wait();
    }

    /// <summary>Waits until everything already sent to the window has been handled.</summary>
    internal IReadOnlyList<string> Heard()
    {
        _dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        return [.. Log];
    }

    protected virtual void Heard(int message, nint wParam, nint lParam) { }

    private nint Hook(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        Heard(message, wParam, lParam);
        return 0;
    }

    public void Dispose()
    {
        _release.Set();
        _dispatcher.InvokeShutdown();
        _thread.Join(5000);
    }
}

/// <summary>A test window with a real menu: File (Open, Save, a grayed item, Recent, which is filled when opened) and Edit.</summary>
internal sealed class MenuTarget : TestTarget
{
    internal const int Grayed = 0x1, Popup = 0x10, Separator = 0x800;

    internal nint Bar, File, Recent, Edit;

    internal MenuTarget() : base(build: target => ((MenuTarget)target).Build()) { }

    private void Build()
    {
        (Bar, File, Recent, Edit) = (CreateMenu(), CreatePopupMenu(), CreatePopupMenu(), CreatePopupMenu());
        AppendMenu(File, 0, 101, "&Open...\tCtrl+O");
        AppendMenu(File, 0, 102, "&Save\tCtrl+S");
        AppendMenu(File, Separator, 0, null);
        AppendMenu(File, Grayed, 103, "Print");
        AppendMenu(File, Popup, Recent, "Recent");
        // Eight entries: GetMenuState puts that number where the separator bit is.
        for (var i = 1; i <= 8; i++) AppendMenu(Edit, 0, (nint)(300 + i), i == 1 ? "Cut && keep" : "Edit " + i);
        AppendMenu(Bar, Popup, File, "&File");
        AppendMenu(Bar, Popup, Edit, "&Edit");
        SetMenu(Handle, Bar);
    }

    protected override void Heard(int message, nint wParam, nint lParam)
    {
        var text = message switch
        {
            0x0211 => "enter loop",
            0x0116 => "init",
            0x0117 => "open " + Name(wParam),
            0x0111 => "command " + (wParam & 0xFFFF),
            0x0125 => "close " + Name(wParam),
            0x0212 => "exit loop",
            _ => null
        };
        if (text is null) return;
        if (message == 0x0117 && wParam == Recent && GetMenuItemCount(Recent) == 0) AppendMenu(Recent, 0, 201, "report.txt");
        Log.Enqueue(text);
    }

    private string Name(nint menu) => menu == File ? "File" : menu == Recent ? "Recent" : menu == Edit ? "Edit" : "?";

    /// <summary>Puts another text on an entry, as a program does when its menu changes.</summary>
    internal void Rename(nint menu, int position, int id, string text) =>
        Do(() => ModifyMenu(menu, (uint)position, 0x400 /* by position */, id, text));

    [DllImport("user32.dll")] private static extern nint CreateMenu();
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, int flags, nint id, string? text);
    [DllImport("user32.dll", EntryPoint = "ModifyMenuW", CharSet = CharSet.Unicode)] private static extern bool ModifyMenu(nint menu, uint item, int flags, nint id, string text);
    [DllImport("user32.dll")] private static extern bool SetMenu(nint window, nint menu);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(nint menu);
}
