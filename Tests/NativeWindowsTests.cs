using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The real calls behind <see cref="WindowMover"/> and Dockhaven Recovery, on windows of the test that nobody sees.</summary>
public class NativeWindowsTests
{
    [Fact]
    public void AWindowIsIdentifiedMovedAndPutBack() => Sta.Run(() =>
    {
        using var source = new HwndSource(new HwndSourceParameters("mover test")
            { WindowStyle = 0x00CF0000 /* overlapped, never shown */, PositionX = 120, PositionY = 130, Width = 640, Height = 480 });
        var window = source.Handle;
        var windows = new NativeWindows();

        using var process = Process.GetCurrentProcess();
        Assert.Equal(new WindowId(window, process.StartTime.ToFileTimeUtc()), windows.Identify(window));
        Assert.Null(windows.Identify(0));
        Assert.Equal(WindowTraits.Own | WindowTraits.Hidden, windows.Traits(window) & ~WindowTraits.Elevated);

        var place = windows.Place(window)!;
        Assert.False(place.Maximized);
        Assert.Equal((640, 480), (place.Bounds.Width, place.Bounds.Height));
        Assert.True(windows.SetBounds(window, new(300, 200, 500, 400)));
        Assert.Equal(new Int32Rect(300, 200, 500, 400), windows.Rects(window)!.Value.Bounds);
        Assert.True(windows.PutBack(window, place));
        Assert.Equal(place.Bounds, windows.Rects(window)!.Value.Bounds);
        Assert.True(windows.Traits(window).HasFlag(WindowTraits.Hidden)); // putting back shows nothing
    });

    /// <summary>
    /// Dockhaven Recovery is built on its own by the compiler Windows ships (C# 5). It is built here the same way and reads the
    /// journal the dock writes: the same program start time, the same pixels.
    /// </summary>
    [Fact]
    public void RecoveryPutsBackWhatTheDocksJournalHolds()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dh-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var restore = CompileRecovery(folder).GetType("Recovery")!.GetMethod("RestoreWindows", BindingFlags.Static | BindingFlags.NonPublic)!;
            var journal = Path.Combine(folder, WindowMover.JournalName);
            Sta.Run(() =>
            {
                var previous = SetThreadDpiAwarenessContext(-4); // real pixels, as in the dock
                try
                {
                    // Shown, but far off every display and never active.
                    using var source = new HwndSource(new HwndSourceParameters("recovery test")
                    {
                        WindowStyle = 0x10CF0000 /* overlapped, visible */, ExtendedWindowStyle = 0x08000080 /* no activate, tool window */,
                        PositionX = -6000, PositionY = -6000, Width = 640, Height = 480
                    });
                    var window = source.Handle;
                    var windows = new NativeWindows();
                    var place = windows.Place(window)!;
                    var mover = new WindowMover(new OffScreenWindows(windows), journal);
                    Assert.Equal(MoveResult.Moved, mover.Move(window, new Int32Rect(-5000, -5000, 500, 400), MoveSource.Tiling));
                    Assert.NotEqual(place.Bounds, windows.Rects(window)!.Value.Bounds);
                    // A second window that is gone: its line must not be in the way.
                    File.AppendAllText(journal, "1 1 4 2 0 5 6 700 500 5 6 700 500" + Environment.NewLine);

                    restore.Invoke(null, [journal]);

                    Assert.Equal(place.Bounds, windows.Rects(window)!.Value.Bounds);
                    Assert.False(File.Exists(journal));
                }
                finally { SetThreadDpiAwarenessContext(previous); }
            });
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (UnauthorizedAccessException) { } catch (IOException) { } // the loaded dll stays
        }
    }

    /// <summary>The real calls, without the two things that are true of a test window: it is ours, and it is far off the screen.</summary>
    private sealed class OffScreenWindows(NativeWindows real) : IWindowSystem
    {
        public WindowId? Identify(nint window) => real.Identify(window);
        public WindowTraits Traits(nint window) => real.Traits(window) & ~(WindowTraits.Own | WindowTraits.Elevated | WindowTraits.Parked);
        public (Int32Rect Bounds, Int32Rect Frame)? Rects(nint window) =>
            real.Rects(window) is { } rects ? (rects.Bounds, rects.Bounds) : null;
        public WindowPlace? Place(nint window) => real.Place(window);
        public void Unmaximize(nint window) => real.Unmaximize(window);
        public bool SetBounds(nint window, Int32Rect bounds) => real.SetBounds(window, bounds);
        public bool PutBack(nint window, WindowPlace place) => real.PutBack(window, place);
    }

    private static Assembly CompileRecovery(string folder)
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        var library = Path.Combine(folder, "recovery.dll");
        var compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using var run = Process.Start(new ProcessStartInfo(compiler,
            $"/nologo /warnaserror /target:library /reference:System.Windows.Forms.dll \"/out:{library}\" \"{Path.Combine(root!, "Recovery", "Recovery.cs")}\"")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var output = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        Assert.True(run.ExitCode == 0, output);
        return Assembly.LoadFrom(library);
    }

    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);
}
