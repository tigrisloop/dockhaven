using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// The pictures of file rows. A file's own icon asks the disk and the shell, which can take seconds, so a row shows the picture
/// of its kind at once and the file's own is read on one other thread, which every window of Quick Search shares.
/// </summary>
public sealed partial class QuickSearchWindow
{
    private readonly Dictionary<string, Task<ImageSource?>> _pictures = new(StringComparer.OrdinalIgnoreCase); // asked once each
    private readonly CancellationTokenSource _pictureReads = new(); // closing drops the reads that still wait
    // Started with the first file row and kept: a read that the disk holds cannot be ended, and so never more than one thread.
    private static Dispatcher? _pictureThread;

    /// <summary>The file's own icon, or null when reading it would reach elsewhere.</summary>
    private Func<string, ImageSource?> _filePicture = path => Files.FilePreviewWindow.NeedsClick(path) ? null : ApplicationIconProvider.GetForFile(path);

    /// <summary>
    /// A disk other than Windows' own may be asleep and take seconds to wake: there the icon stays the one of the name.
    /// </summary>
    private FrameworkElement FilePicture(string path, bool isApp)
    {
        var readsOwn = isApp || !ShortcutPolicy.IsLocalFullPath(path) || FileSource.OnSystemDrive(path);
        if (readsOwn && _pictures.TryGetValue(path, out var read) && read is { IsCompletedSuccessfully: true, Result: { } known } && !ShellHelper.IsStandIn(known)) return Drawn(known);
        // Each row's own holder: an answer that comes late can only land in the row it was asked for.
        var holder = new Decorator { Width = 28, Height = 28, Child = Drawn(ApplicationIconProvider.GetForKind(path)) };
        if (!readsOwn) return holder;
        if (!_pictures.TryGetValue(path, out var asked))
        {
            var reader = _filePicture;
            _pictures[path] = asked = (_pictureThread ??= StartPictureThread())
                .InvokeAsync(() => reader(path), DispatcherPriority.Normal, _pictureReads.Token).Task;
        }
        asked.ContinueWith(answer => Dispatcher.BeginInvoke(() =>
        {
            // A read that failed, or gave nothing, leaves the picture of the kind.
            if (answer is not { IsCompletedSuccessfully: true, Result: { } own }) return;
            if (ShellHelper.IsStandIn(own)) _pictures.Remove(path); // not kept: the next row asks again
            else holder.Child = Drawn(own);
        }), TaskScheduler.Default);
        return holder;

        static FrameworkElement Drawn(ImageSource? source) =>
            source is null || ShellHelper.IsStandIn(source) ? Ui.Icon("IconFile", 18) : new Image { Source = source, Width = 28, Height = 28, Stretch = Stretch.Uniform };
    }

    private static Dispatcher StartPictureThread()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Dockhaven Quick Search pictures" };
        thread.SetApartmentState(ApartmentState.STA); // the shell wants it
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }
}
