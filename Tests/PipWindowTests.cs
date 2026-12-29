using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Tests;

/// <summary>Every window here is the test's own and cloaked: nobody sees it. Windows gives a real thumbnail of the source.</summary>
[Collection("UiText")]
public class PipWindowTests
{
    [Fact]
    public void TheWindowIsAlwaysOnTopSeeThroughAndShowsAPictureOfTheSource() => OnPip((pip, handle) =>
    {
        pip.Update(PipState.Live);
        Pump();

        Assert.True(pip.HasPicture);
        Assert.True(pip.IsVisible);
        var style = GetWindowLongPtr(handle, -20).ToInt64();
        Assert.Equal(0x8L | 0x80 | 0x80000, style & (0x8 | 0x80 | 0x80000 | 0x20)); // on top, tool window, layered; takes clicks
        Assert.True(MinimizeGuard.IsWatching(pip));
    });

    [Fact]
    public void ClickThroughAndOpacityAreTheWindowsOwnStyles() => OnPip((pip, handle) =>
    {
        pip.Update(PipState.Live);

        pip.ClickThrough = true;
        pip.Alpha = 5; // never invisible
        Assert.Equal(0x20, GetWindowLongPtr(handle, -20).ToInt64() & 0x20);
        Assert.True(GetLayeredWindowAttributes(handle, out _, out var alpha, out _));
        Assert.Equal(PipWindow.LeastAlpha, pip.Alpha);
        Assert.Equal((byte)Math.Round(PipWindow.LeastAlpha * 2.55), alpha);

        pip.ClickThrough = false;
        Assert.Equal(0, GetWindowLongPtr(handle, -20).ToInt64() & 0x20);
    });

    [Fact]
    public void ThePictureIsDroppedWhenThereIsNothingToShowAndComesBack() => OnPip((pip, handle) =>
    {
        pip.Update(PipState.Live);
        pip.Update(PipState.Minimized);
        Assert.False(pip.HasPicture);
        Assert.Equal(UiText.Get("Pip_Minimized"), pip.Note);

        pip.Update(PipState.Asleep);
        Assert.False(pip.HasPicture);
        Assert.Equal("", pip.Note);

        pip.Update(PipState.Live);
        Assert.True(pip.HasPicture);
        pip.Hide();
        Assert.False(pip.HasPicture);
        pip.Show();
        Assert.True(pip.HasPicture);
    });

    [Fact]
    public void ItStandsInItsCornerAndTakesTheShapeOfTheChosenArea() => OnPip((pip, handle) =>
    {
        pip.Update(PipState.Live);
        Pump();
        Assert.True(Displays.TryGetAreas(Displays.MonitorFromWindow(handle, 2), out _, out var work));
        var whole = Displays.Bounds(handle);
        Assert.True(whole.X + whole.Width > work.X + work.Width - 80 && whole.Y + whole.Height > work.Y + work.Height - 80, whole.ToString());

        pip.Area = new Rect(0, 0, 0.25, 1); // a tall part
        Pump();
        var part = Displays.Bounds(handle);
        Assert.True(part.Width < whole.Width, $"{part} {whole}");
        Assert.Equal(whole.X + whole.Width, part.X + part.Width); // the same right edge

        pip.MoveTo(PipCorner.TopLeft);
        var moved = Displays.Bounds(handle);
        Assert.True(moved.X < work.X + 80 && moved.Y < work.Y + 80, moved.ToString());
    });

    [Fact]
    public void ItIsMovedOntoItsDisplayBeforeItGetsItsSize() => OnPip((pip, handle) =>
    {
        var moves = Record(pip);

        pip.Update(PipState.Live);

        // Coming from a display with another scale, Windows resizes the window on the way: first there as a dot, then the size.
        Assert.Equal(2, moves.Count);
        Assert.Equal((1, 1), (moves[0].Width, moves[0].Height));
        Assert.True(Displays.TryGetAreas(Displays.MonitorFromWindow(handle, 2), out _, out var work));
        Assert.True(moves[0].X > work.X && moves[0].X < work.X + work.Width && moves[0].Y > work.Y && moves[0].Y < work.Y + work.Height, moves[0].ToString());
        Assert.True(moves[1].Width > 1 && moves[1] == Displays.Bounds(handle), moves[1].ToString());
    });

    [Theory]
    [InlineData(0x007E, 0)] // WM_DISPLAYCHANGE
    [InlineData(0x001A, 0x002F)] // WM_SETTINGCHANGE, SPI_SETWORKAREA
    public void AfterAChangeOfTheDisplayItIsBackInItsCorner(int message, int what) => OnPip((pip, handle) =>
    {
        pip.Update(PipState.Live);
        Pump();
        var corner = Displays.Bounds(handle);
        Displays.Move(handle, new Int32Rect(corner.X / 3, corner.Y / 3, corner.Width / 2, corner.Height / 2)); // left as the old display had it
        var moves = Record(pip);

        for (var n = 0; n < 3; n++) SendMessage(handle, message, what, 0);
        Assert.Empty(moves); // after the message, and after what WPF itself does with it
        Pump();

        Assert.Equal([corner], moves);
        Assert.Equal(corner, Displays.Bounds(handle));
    });

    [Fact]
    public void ADraggedOneStaysWhereItIsButNeverOutsideTheWorkArea() => OnPip((pip, handle) =>
    {
        pip.Update(PipState.Live);
        Pump();
        Assert.True(Displays.TryGetAreas(Displays.MonitorFromWindow(handle, 2), out _, out var work));
        var size = Displays.Bounds(handle);
        pip.Dragged = true;

        var inside = new Int32Rect(work.X + 100, work.Y + 120, size.Width, size.Height);
        Displays.Move(handle, inside);
        SendMessage(handle, 0x007E, 0, 0);
        Pump();
        Assert.Equal(inside, Displays.Bounds(handle));

        Displays.Move(handle, new Int32Rect(work.X + work.Width - 40, work.Y + 120, size.Width, size.Height));
        SendMessage(handle, 0x007E, 0, 0);
        Pump();
        Assert.Equal(new Int32Rect(work.X + work.Width - size.Width, work.Y + 120, size.Width, size.Height), Displays.Bounds(handle));

        pip.MoveTo(PipCorner.TopLeft); // a corner chosen from the menu: it follows the corner again
        Assert.False(pip.Dragged);
    });

    [Fact]
    public void ClosingItSaysSoOnceAndLetsTheThumbnailGo() => OnPip((pip, handle) =>
    {
        var gone = 0;
        pip.Gone += () => gone++;
        pip.Update(PipState.Live);

        pip.Close();

        Assert.Equal(1, gone);
        Assert.False(pip.HasPicture);
        pip.Update(PipState.Live); // a late event: nothing comes back
        Assert.False(pip.HasPicture);
    });

    [Fact]
    public void TheDockMenuListsTheSwitchesForAWindowThatIgnoresTheMouse() => Sta.Run(() =>
    {
        var pc = new PipHost(new WindowEvents((_, _, _, _) => 1, _ => { }, window => window), new Fake());
        var menu = new ContextMenu();

        PipMenu.Add(menu, 0, pc, _ => { });
        Assert.Empty(menu.Items); // nothing pinned, no window: no item

        PipMenu.Add(menu, 10, pc, _ => { });
        PipMenu.Add(menu, 10, pc, _ => { });
        Assert.Equal(["Pip_Whole", "Pip_Area"], Headers(Assert.Single(menu.Items.OfType<MenuItem>())));

        var view = pc.Open(10)!;
        PipMenu.Add(menu, 0, pc, _ => { });
        var root = Assert.Single(menu.Items.OfType<MenuItem>());
        Assert.Equal(["Pip_ClickThrough", "Pip_Opacity", "Pip_Corner", "Pip_Area", "Pip_Whole", "Pip_Close"], Headers(root));

        var through = root.Items.OfType<MenuItem>().First();
        through.IsChecked = true;
        through.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.True(view.ClickThrough);

        pc.Open(11);
        PipMenu.Add(menu, 0, pc, _ => { });
        Assert.Equal(2, Assert.Single(menu.Items.OfType<MenuItem>()).Items.Count); // one per window, by title
    });

    private static string[] Headers(MenuItem item) => item.Items.OfType<MenuItem>()
        .Select(child => Keys.FirstOrDefault(key => UiText.Get(key) == (string)child.Header) ?? (string)child.Header).ToArray();

    private static readonly string[] Keys = ["Pip_Whole", "Pip_Area", "Pip_ClickThrough", "Pip_Opacity", "Pip_Corner", "Pip_Close"];

    private sealed class Fake : IPipSystem
    {
        public bool Exists(nint window) => true;
        public bool Minimized(nint window) => false;
        public bool Shown(nint window) => true;
        public bool Paused => false;
        public bool FullScreen => false;
        public IDisposable WatchPause(Action changed) => new System.IO.MemoryStream();
        public IPipView Create(nint source, PipCorner corner) => new View(source, corner);
        public void Report(string key, string? title) { }
        public void Later(Action action) => action();
    }

    private sealed class View(nint source, PipCorner corner) : IPipView
    {
        public nint Source => source;
        public string Title => "a_window " + source;
        public PipCorner Corner => corner;
        public bool ClickThrough { get; set; }
        public int Alpha { get; set; } = 100;
        public Rect? Area { get; set; }
        public event Action? Gone;
        public void Update(PipState state) { }
        public void MoveTo(PipCorner to) { }
        public void Close() => Gone?.Invoke();
    }

    private static List<Int32Rect> Record(PipWindow pip)
    {
        var moves = new List<Int32Rect>();
        pip.Mover = (window, area) =>
        {
            moves.Add(area);
            Displays.Move(window, area);
        };
        return moves;
    }

    private static void OnPip(Action<PipWindow, nint> body) => Sta.Run(() =>
    {
        using var source = new HwndSource(new HwndSourceParameters("Dockhaven test source")
            { WindowStyle = unchecked((int)0x80000000), PositionX = 40, PositionY = 40, Width = 800, Height = 450 });
        source.RootVisual = new Border { Background = Brushes.Teal };
        Cloak(source.Handle);
        ShowWindow(source.Handle, 4);
        var pip = new PipWindow(source.Handle, "source", PipCorner.BottomRight, _ => { });
        try
        {
            Assert.True(pip.Prepare());
            var handle = new WindowInteropHelper(pip).Handle;
            Cloak(handle);
            body(pip, handle);
        }
        finally
        {
            pip.Close();
            Pump();
        }
    });

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static void Cloak(nint window)
    {
        var on = 1;
        Assert.Equal(0, DwmSetWindowAttribute(window, 13 /* DWMWA_CLOAK */, ref on, sizeof(int)));
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint window, out uint key, out byte alpha, out uint flags);
}
