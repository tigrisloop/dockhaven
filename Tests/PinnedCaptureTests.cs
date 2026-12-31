using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;
using static Dockhaven.Tests.CaptureMarksTests;

namespace Dockhaven.Tests;

/// <summary>Stands in for the clipboard, the save folder and the pins, so that no test touches the person's own.</summary>
internal sealed class Sent : IDisposable
{
    internal readonly List<Color[][]> Copied = [], Pinned = [];
    internal readonly List<bool> PinnedKeepable = [];
    internal bool ClipboardBusy, PinsFull;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dockhaven-capture-");
    internal string Folder;
    internal Sent() => Folder = _root.FullName;
    public void Dispose() => _root.Delete(true);

    internal CaptureTargets To => new(
        picture => { if (ClipboardBusy) return false; Copied.Add(Pixels(picture)); return true; },
        () => Folder,
        (picture, keepable) => { if (PinsFull) return false; Pinned.Add(Pixels(picture)); PinnedKeepable.Add(keepable); return true; });

    internal string[] Files => Directory.GetFiles(_root.FullName).Order().ToArray();

    internal Color[][] Saved()
    {
        using var file = File.OpenRead(Assert.Single(Files));
        return Pixels(new PngBitmapDecoder(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0]);
    }
}

/// <summary>A capture pinned on screen, on made-up pictures. No window is shown.</summary>
[Collection("UiText")]
public sealed class PinnedCaptureTests : IDisposable
{
    private readonly AppLanguage _before = UiText.Current.Language;
    private readonly Sent _sent = new();

    public void Dispose()
    {
        UiText.Current.SetLanguage(_before);
        _sent.Dispose();
    }

    private static BitmapSource Page() => Picture(200, 100, (x, y) => (x + y) % 2 == 0 ? Colors.Black : Colors.White);

    private void With(Action<PinnedCaptureWindow> body) => Sta.Run(() =>
    {
        TestApplication.Ensure();
        var pin = PinnedCaptureWindow.TryCreate(Page(), _sent.To)!;
        try { body(pin); }
        finally { PinnedCaptureWindow.CloseAll(); }
    });

    [Fact]
    public void ThePinShowsThePictureOnTopWithoutAPlaceInTheTaskbar() => With(pin =>
    {
        Assert.True(pin.Topmost);
        Assert.False(pin.ShowInTaskbar);
        Assert.Equal(WindowStyle.None, pin.WindowStyle);
        Assert.Equal(Pixels(Page()), Pixels(pin.Shown!));
    });

    [Fact]
    public void ItHasNamesForTheScreenReaderAndAMenu() => With(pin =>
    {
        Assert.NotEmpty(pin.Title);
        Assert.True(pin.Surface.Focusable);
        Assert.NotEmpty(AutomationProperties.GetName(pin.Surface));
        Assert.NotEmpty(AutomationProperties.GetHelpText(pin.Surface));
        var buttons = ScreenReader.Walk((DependencyObject)pin.Content).OfType<Button>().ToList();
        Assert.All(buttons, button => Assert.NotEmpty(AutomationProperties.GetName(button)));
        var items = pin.Surface.ContextMenu!.Items.OfType<MenuItem>().ToList();
        Assert.Equal(4, items.Count); // copy, save, close, close all
        Assert.Equal(4, items.Select(i => i.Header).Distinct().Count());
    });

    [Fact]
    public void CopyAndSaveGiveExactlyThePinnedPicture() => With(pin =>
    {
        Assert.True(pin.Command(Key.C, ModifierKeys.Control));
        Assert.Equal(Pixels(Page()), Assert.Single(_sent.Copied));
        Assert.True(pin.Command(Key.S, ModifierKeys.Control));
        Assert.True(pin.Command(Key.S, ModifierKeys.Control));
        Assert.Equal(Pixels(Page()), _sent.Saved()); // one file, however often
    });

    [Fact]
    public void TheArrowKeysMoveIt() => With(pin =>
    {
        (pin.Left, pin.Top) = (100, 100);
        Assert.True(pin.Command(Key.Right, ModifierKeys.None));
        Assert.True(pin.Command(Key.Down, ModifierKeys.Shift));
        Assert.Equal((108.0, 101.0), (pin.Left, pin.Top));
        Assert.False(pin.Command(Key.A, ModifierKeys.None));
    });

    [Fact]
    public void EscClosesOneAndShiftEscClosesAll() => With(first =>
    {
        PinnedCaptureWindow.TryCreate(Page(), _sent.To);
        PinnedCaptureWindow.TryCreate(Page(), _sent.To);
        Assert.True(first.Command(Key.Escape, ModifierKeys.None));
        Assert.Equal(2, PinnedCaptureWindow.All.Count);
        Assert.Null(first.Shown); // the picture is let go
        Assert.True(PinnedCaptureWindow.All[0].Command(Key.Escape, ModifierKeys.Shift));
        Assert.Empty(PinnedCaptureWindow.All);
    });

    [Fact]
    public void OnlySoManyCanBePinned() => With(first =>
    {
        while (PinnedCaptureWindow.All.Count < PinnedCaptureWindow.Limit) Assert.NotNull(PinnedCaptureWindow.TryCreate(Page(), _sent.To));
        Assert.Null(PinnedCaptureWindow.TryCreate(Page(), _sent.To));
        first.Close();
        Assert.NotNull(PinnedCaptureWindow.TryCreate(Page(), _sent.To));
    });

    [Fact]
    public void TheCommandClosesEveryPin() => With(_ =>
    {
        PinnedCaptureWindow.TryCreate(Page(), _sent.To);
        Assert.True(WindowsCommands.Run(WindowsCommands.All.Single(c => c.Id == SystemCommandId.ClosePins)));
        Assert.Empty(PinnedCaptureWindow.All);
    });

    [Theory]
    [InlineData(1000, 500, 2.0, 500, 250)]     // one pixel of the screen for one of the capture
    [InlineData(4000, 2000, 1.0, 1000, 500)]   // never larger than allowed, in its own shape
    [InlineData(10, 10, 1.0, 10, 10)]
    public void ItsSizeFollowsThePictureAndTheScreen(int wide, int high, double scale, double width, double height) =>
        Assert.Equal(new Size(width, height), PinnedCaptureWindow.Fit(wide, high, scale, new Size(1000, 800)));

    [Fact]
    public void APinIsPutWhollyOnItsDisplay() => With(pin =>
    {
        var work = SystemParameters.WorkArea; // read only
        (pin.Left, pin.Top) = (work.Right - 20, work.Top - 500);
        pin.Resize(place: true);
        Assert.InRange(pin.Left, work.Left, work.Right - pin.Width);
        Assert.InRange(pin.Top, work.Top, work.Bottom - pin.Height);
    });

    [Fact]
    public void APinLetGoPartlyOffItsDisplayComesBackOnIt() => With(pin =>
    {
        var work = SystemParameters.WorkArea; // read only
        pin.Resize(place: true); // its size is already right for this display, as after a move between two of one scaling
        (pin.Left, pin.Top) = (work.Right - 20, work.Top + 10);
        pin.Dragged();
        Assert.InRange(pin.Left, work.Left, work.Right - pin.Width);
    });

    [Fact]
    public void ThePictureIsNotMirroredInArabic()
    {
        UiText.Current.SetLanguage(AppLanguage.Arabic);
        With(pin =>
        {
            Assert.Equal(FlowDirection.LeftToRight, pin.PictureDirection);
            Assert.Equal(FlowDirection.RightToLeft, pin.Surface.ContextMenu!.FlowDirection);
        });
    }
}
