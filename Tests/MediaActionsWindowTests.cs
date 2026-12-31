using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Files;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The quick actions window and the two places that open it. No window is shown; files live in a temp folder of this test.</summary>
[Collection("UiText")]
public sealed class MediaActionsWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-media-window-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string[] Names() => [.. Directory.GetFiles(_folder).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)];

    private string Png(string name, BitmapEncoder? encoder = null, int frames = 1)
    {
        encoder ??= new PngBitmapEncoder();
        for (var i = 0; i < frames; i++)
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(40, 20, 96, 96, PixelFormats.Bgra32, null, new byte[40 * 20 * 4], 160)));
        var path = Path.Combine(_folder, name);
        using var output = File.Create(path);
        encoder.Save(output);
        return path;
    }

    private static void Ui(Func<Task> body)
    {
        // The App is made on a thread that never pumps: pumping its dispatcher would run App.OnStartup, which starts the dock.
        Sta.Run(() => TestApplication.Ensure());
        Sta.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var frame = new DispatcherFrame();
            var task = body();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            task.GetAwaiter().GetResult();
        });
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static Task<bool> NoBin(string path) => throw new InvalidOperationException("nothing may be recycled here");

    [Fact]
    public void OnlyAPinnedPictureOrVideoGetsTheMenuEntry() => Ui(() =>
    {
        var opened = new List<string>();
        var menu = new ContextMenu();
        foreach (var (path, pinned) in new[] { (@"C:\x\a.exe", true), (@"C:\x\a.png", false), (@"\\host\share\a.png", true) })
        {
            MainWindow.MediaActionsMenu(menu, path, pinned, opened.Add);
            Assert.Empty(menu.Items);
        }
        MainWindow.MediaActionsMenu(menu, @"C:\x\a.png", true, opened.Add);
        MainWindow.MediaActionsMenu(menu, @"C:\x\b.mp4", true, opened.Add); // the menu is used again for the next pin
        var item = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
        Assert.Equal(UiText.Get("MediaActions"), item.Header);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal([@"C:\x\b.mp4"], opened);
        MainWindow.MediaActionsMenu(menu, @"C:\x\c.txt", true, opened.Add);
        Assert.Empty(menu.Items);
        return Task.CompletedTask;
    });

    [Fact]
    public void ThePreviewOffersItForPicturesAndVideos() => Ui(async () =>
    {
        var text = Path.Combine(_folder, "b.txt");
        File.WriteAllText(text, "x");
        var picture = Png("a.png");
        var window = new FilePreviewWindow(null, [text]);
        await window.Load();
        Assert.NotEqual(Visibility.Visible, window.QuickActions.Visibility);
        window.Close();

        window = new FilePreviewWindow(null, [picture]);
        var opened = new List<string>();
        window.OpenActions = opened.Add;
        await window.Load();
        Assert.Equal(Visibility.Visible, window.QuickActions.Visibility);
        Assert.Equal(UiText.Get("MediaActions"), AutomationProperties.GetName(window.QuickActions));
        Click(window.QuickActions);
        Assert.Equal([picture], opened);
        Assert.Null(window.Body.Child); // closed: nothing holds the file when it is replaced
    });

    [Fact]
    public void APictureIsSavedAsChosen() => Ui(async () =>
    {
        var source = Png("a.png");
        var window = new MediaActionsWindow(source, NoBin);
        await window.Load();
        Assert.True(window.Start.IsEnabled);
        Assert.Equal("PNG", ((ComboBoxItem)window.Format.SelectedItem).Content);
        Assert.Equal(Visibility.Collapsed, window.Quality.Visibility); // PNG has none
        window.Format.SelectedIndex = window.Format.Items.Cast<ComboBoxItem>().ToList().FindIndex(item => (string)item.Content == "JPEG");
        Assert.Equal(Visibility.Visible, window.Quality.Visibility);
        window.Size.SelectedIndex = window.Size.Items.Cast<ComboBoxItem>().ToList().FindIndex(item => Equals(item.Tag, (50, 0)));
        Click(window.Start);
        await window.Pending;
        Assert.Equal(["a.jpg", "a.png"], Names());
        Assert.Equal((20, 10), await ImageActions.Info(Path.Combine(_folder, "a.jpg")) is var made ? (made.Width, made.Height) : default);
        Assert.Equal(string.Format(UiText.Get("MediaDone"), "a.jpg"), window.Status.Text);
        Assert.True(window.Start.IsEnabled);
        window.Close();
    });

    [Fact]
    public void AfterAReplaceThereIsNothingMoreToSave() => Ui(async () =>
    {
        var source = Png("a.png");
        var window = new MediaActionsWindow(source, path => { File.Delete(path); return Task.FromResult(true); });
        await window.Load();
        window.Replace.IsChecked = true;
        Click(window.Start);
        await window.Pending;
        Assert.Equal(["a.png"], Names());
        Assert.False(window.Start.IsEnabled);
        window.Close();
    });

    [Fact]
    public void SeveralFramesTurnReplacingOff() => Ui(async () =>
    {
        var window = new MediaActionsWindow(Png("a.gif", new GifBitmapEncoder(), frames: 2), NoBin);
        await window.Load();
        Assert.False(window.Replace.IsEnabled);
        Assert.Contains(UiText.Get("MediaSeveralFrames"), window.Note.Text);
        window.Close();
    });

    [Fact]
    public void TheNoteSaysWhenSeeThroughPartsTurnWhite() => Ui(async () =>
    {
        var window = new MediaActionsWindow(Png("a.png"), NoBin);
        await window.Load();
        foreach (var (kind, white) in new[] { ("PNG", false), ("JPEG", true), ("TIFF", false), ("GIF", true), ("BMP", true), ("PNG", false) })
        {
            window.Format.SelectedIndex = window.Format.Items.Cast<ComboBoxItem>().ToList().FindIndex(item => (string)item.Content == kind);
            Assert.Equal(white, window.Note.Text.Contains(UiText.Get("MediaOnWhite")));
            Assert.Contains(UiText.Get("MediaNoDetails"), window.Note.Text);
        }
        window.Close();
    });

    [Fact]
    public void QuittingDuringAVideoJobLeavesNoUnfinishedFile() => Ui(async () =>
    {
        var window = new MediaActionsWindow(await MediaActionsTests.MakeVideo(_folder, "clip.mp4", 60), NoBin);
        await window.Load();
        window.Replace.IsChecked = true;
        Click(window.Start);
        for (var i = 0; i < 500 && Names().Length < 2; i++) Thread.Sleep(10); // until the new file is begun
        Assert.Equal(2, Names().Length);

        // As at quitting: the window's own thread waits, so nothing of the job may need it.
        MediaOutput.CancelAll(TimeSpan.FromSeconds(20));

        Assert.Equal(["clip.mp4"], Names());
        await window.Pending.WaitAsync(TimeSpan.FromSeconds(30));
        window.Close();
    });

    [Fact]
    public void AFileWindowsCannotReadSaysSoAndOffersNothing() => Ui(async () =>
    {
        var broken = Path.Combine(_folder, "a.jpg");
        File.WriteAllText(broken, "no");
        var window = new MediaActionsWindow(broken, NoBin);
        await window.Load();
        Assert.False(window.Start.IsEnabled);
        Assert.Equal(UiText.Get("MediaCannotRead"), window.Status.Text);
        window.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancelOrCloseEndsAVideoJobWithOnlyTheOriginalLeft(bool close) => Ui(async () =>
    {
        var source = await MediaActionsTests.MakeVideo(_folder, "clip.mp4", 60);
        var window = new MediaActionsWindow(source, NoBin);
        await window.Load();
        Assert.Equal(Visibility.Visible, window.TrimStart.Visibility);
        window.Replace.IsChecked = true;
        Click(window.Start);
        Assert.False(window.Start.IsEnabled);
        if (close) window.Close();
        else Click(window.Stop);
        await window.Pending.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(["clip.mp4"], Names());
        if (!close)
        {
            Assert.Equal(UiText.Get("MediaCanceled"), window.Status.Text);
            Assert.True(window.Start.IsEnabled);
            window.Close();
        }
    });

    [Fact]
    public void ATrimThatMakesNoSenseIsSaidAndNothingRuns() => Ui(async () =>
    {
        var window = new MediaActionsWindow(await MediaActionsTests.MakeVideo(_folder, "clip.mp4", 2), NoBin);
        await window.Load();
        window.TrimStart.Text = "0:09";
        Click(window.Start);
        await window.Pending;
        Assert.Equal(UiText.Get("MediaBadTrim"), window.Status.Text);
        Assert.Equal(["clip.mp4"], Names());
        window.TrimStart.Text = "";
        window.TrimEnd.Text = "0:01";
        Click(window.Start);
        await window.Pending.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(["clip (2).mp4", "clip.mp4"], Names());
        window.Close();
    });
}
