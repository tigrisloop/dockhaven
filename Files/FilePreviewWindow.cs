using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Dockhaven.Widgets;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Dockhaven.Files;

/// <summary>One file the preview can step to.</summary>
internal sealed record PreviewFile(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public FileKind Kind => FileKinds.Of(Path);
}

/// <summary>
/// Shows a picture, a text, the first page of a PDF, or plays sound or video. Every file is treated as hostile: sizes are capped,
/// nothing is launched, and a file whose bytes are elsewhere (network share, mapped drive, online-only) is not touched before a click.
/// </summary>
internal sealed class FilePreviewWindow : Window
{
    private const int TextLimit = 16_384;
    private const int ImageEdge = 1_600;
    internal const long ByteLimit = 64 * 1024 * 1024;
    internal const long PixelLimit = 100_000_000;
    internal const FileAttributes OnlineOnly = FileAttributes.Offline | (FileAttributes)0x00440000; // recall on open or on data access

    private readonly PreviewFile[] _files;
    private readonly Func<string, DriveType>? _drive;
    private readonly TextBlock _heading;
    private readonly Button _previous, _next;
    private CancellationTokenSource? _load;
    private MediaElement? _media;
    private int _index;
    private bool _playing;

    internal Border Body { get; }
    internal Button Play { get; }
    internal Button QuickActions { get; }
    /// <summary>What <see cref="QuickActions"/> opens, once this window is closed and holds the file no more.</summary>
    internal Action<string> OpenActions { get; set; } = MediaActionsWindow.Open;
    /// <summary>The last read a click started.</summary>
    internal Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>The one way in for other features: a full path to a file. Nothing is read before the window is up.</summary>
    internal static FilePreviewWindow Open(string path, Window? owner = null, IReadOnlyList<(string Name, Action Run)>? actions = null)
    {
        var window = new FilePreviewWindow(owner, [path], actions: actions);
        window.Show();
        window.Activate();
        return window;
    }

    internal FilePreviewWindow(Window? owner, IReadOnlyList<string> paths, int index = 0, Func<string, DriveType>? drive = null, IReadOnlyList<(string Name, Action Run)>? actions = null)
    {
        _files = [.. paths.Select(path => new PreviewFile(path))];
        _index = index;
        _drive = drive;
        Owner = owner;
        ShowInTaskbar = owner is null;
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        Width = 820;
        Height = 620;
        MinWidth = 320;
        MinHeight = 220;
        FlowDirection = UiText.Current.FlowDirection;
        Language = UiText.ContentLanguage;
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");

        _heading = Ui.Text("", 16, FontWeights.SemiBold);
        _heading.Margin = new Thickness(2, 0, 12, 0);
        Body = new Border { Margin = new Thickness(0, 12, 0, 0), ClipToBounds = true };
        _previous = PreviewButton("‹", UiText.Get("FilePreviewPrevious"), () => Move(-1));
        _next = PreviewButton("›", UiText.Get("FilePreviewNext"), () => Move(1));
        _previous.Visibility = _next.Visibility = _files.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        Play = PreviewButton("", "", () => Pending = TogglePlayback());
        Play.Width = double.NaN;
        Play.MinWidth = 80;
        Play.Visibility = Visibility.Collapsed;
        QuickActions = PreviewButton(UiText.Get("MediaActions"), UiText.Get("MediaActions"), () =>
        {
            var path = _files[_index].Path;
            Close();
            OpenActions(path);
        });
        QuickActions.Width = double.NaN;
        QuickActions.Padding = new Thickness(10, 0, 10, 0);
        var toolbar = new DockPanel();
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { _previous, _next, Play, QuickActions }) controls.Children.Add(button);
        DockPanel.SetDock(controls, Dock.Right);
        toolbar.Children.Add(controls);
        toolbar.Children.Add(_heading);
        // Rows, added from the top down: Tab goes through the preview before the buttons under it.
        var root = new Grid { Margin = new Thickness(16) };
        foreach (var height in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            root.RowDefinitions.Add(new RowDefinition { Height = height });
        root.Children.Add(toolbar);
        Grid.SetRow(Body, 1);
        root.Children.Add(Body);
        if (actions is { Count: > 0 })
        {
            var bar = ActionBar(actions);
            Grid.SetRow(bar, 2);
            root.Children.Add(bar);
        }
        Content = root;

        Loaded += (_, _) => Pending = Load();
        Closed += (_, _) => StopPreview();
        PreviewKeyDown += (_, e) =>
        {
            // A held Enter (the one that opened this window) must not press the focused button.
            if (e.Key == Key.Enter && e.IsRepeat) { e.Handled = true; return; }
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && actions is [var first, ..])
            {
                e.Handled = true;
                first.Run();
                Close();
                return;
            }
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            var rtl = FlowDirection == FlowDirection.RightToLeft;
            switch (e.Key)
            {
                case Key.Escape: Close(); break;
                // With one file, or in the text, the arrows are not the window's: they move the caret.
                case Key.Left when _files.Length > 1 && e.OriginalSource is not TextBox: Move(rtl ? 1 : -1); break;
                case Key.Right when _files.Length > 1 && e.OriginalSource is not TextBox: Move(rtl ? -1 : 1); break;
                default: return;
            }
            e.Handled = true;
        };
    }

    /// <summary>
    /// True when reading the file would reach over the network. Looks only at local things: the text of the path, the kind of the
    /// drive, and each folder's link target and attributes, from the drive down so that no link is followed before it was judged.
    /// Without <paramref name="cloud"/> a file kept only in the cloud counts as here: asking whether it is there downloads nothing.
    /// </summary>
    internal static bool NeedsClick(string path, Func<string, DriveType>? drive = null, int depth = 0, bool cloud = true)
    {
        if (ShortcutPolicy.IsNetworkPath(path) || depth > 8) return true;
        if (!Path.IsPathFullyQualified(path)) return false;
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full)!;
            if (ShortcutPolicy.IsNetworkPath(full)) return false; // a device name such as C:\x\CON: there is no file to read
            if ((drive ?? (r => new DriveInfo(r).DriveType))(root) == DriveType.Network) return true;
            var current = root;
            var parts = full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                current = Path.Combine(current, parts[i]);
                var info = new FileInfo(current);
                if ((int)info.Attributes == -1) return false; // nothing there
                if (cloud && (info.Attributes & OnlineOnly) != 0) return true;
                if ((info.Attributes & FileAttributes.ReparsePoint) == 0 || info.LinkTarget is not { } target) continue;
                var next = Path.GetFullPath(target, Path.GetDirectoryName(current)!);
                // Anything but a plain drive path (a share, a volume name) counts as elsewhere.
                if (next.Length < 3 || next[1] != ':') return true;
                return NeedsClick(Path.Combine([next, .. parts[(i + 1)..]]), drive, depth + 1, cloud);
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true; // cannot tell: ask first
        }
    }

    private static bool IsDevice(string path) => ShortcutPolicy.IsNetworkPath(path) && path.Length > 3 && path[2] == '.';

    /// <summary>
    /// The caller's buttons under the preview (open in its app, open the folder). The window itself launches nothing. The first
    /// one is what Ctrl+Enter does, and has the keyboard focus.
    /// </summary>
    private StackPanel ActionBar(IReadOnlyList<(string Name, Action Run)> actions)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (name, run) in actions)
        {
            var button = new Button { Content = name, Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(8, 0, 0, 0) };
            UseStyle(button, "WidgetPillButton");
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) => { run(); Close(); };
            bar.Children.Add(button);
        }
        Loaded += (_, _) => bar.Children[0].Focus();
        return bar;
    }

    private Button PreviewButton(string content, string name, Action action)
    {
        var button = new Button { Content = content, Margin = new Thickness(2, 0, 0, 0), Width = 34, Height = 32 };
        UseStyle(button, "WidgetIconButton");
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>The app's button styles hide the keyboard focus; put Windows' own frame back.</summary>
    private static void UseStyle(Button button, string key)
    {
        button.SetResourceReference(StyleProperty, key);
        button.SetResourceReference(FocusVisualStyleProperty, SystemParameters.FocusVisualStyleKey);
    }

    private void Move(int step)
    {
        var index = _index + step;
        if (index < 0 || index >= _files.Length) return;
        _index = index;
        Pending = Load();
    }

    private void StopPreview()
    {
        _load?.Cancel();
        _load = null;
        if (_media is { } media)
        {
            _media = null;
            media.Close();
            media.Source = null;
        }
        Body.Child = null;
        _playing = false;
        Play.Visibility = Visibility.Collapsed;
    }

    /// <summary>Shows the current file; <paramref name="clicked"/> is the permission to fetch one that is elsewhere.</summary>
    internal async Task Load(bool clicked = false)
    {
        StopPreview();
        var file = _files[_index];
        Title = UiText.Get("FilePreviewTitle") + " — " + file.Name;
        _heading.Text = file.Name;
        _heading.ToolTip = file.Name;
        QuickActions.Visibility = MediaOutput.Offers(file.Path) ? Visibility.Visible : Visibility.Collapsed;
        _previous.IsEnabled = _index > 0;
        _next.IsEnabled = _index < _files.Length - 1;
        Say(Message("FilePreviewLoading"));
        var load = _load = new CancellationTokenSource();
        var token = load.Token;
        // Devices and pipes (\\.\) and relative names are not files to preview.
        if (IsDevice(file.Path) || !Path.IsPathFullyQualified(file.Path))
        {
            Say(Message("FilePreviewUnavailable"));
            return;
        }
        try
        {
            if (!clicked && await Task.Run(() => NeedsClick(file.Path, _drive), token))
            {
                if (!token.IsCancellationRequested) AskFirst();
                return;
            }
            token.ThrowIfCancellationRequested();
            if (file.Kind is FileKind.Audio or FileKind.Video)
            {
                ShowMedia(file);
                if (clicked) Play.Focus();
                return;
            }

            var result = await Task.Run(() => Read(file, clicked, token), token);
            token.ThrowIfCancellationRequested();
            if (ReferenceEquals(result, Elsewhere))
            {
                AskFirst();
                return;
            }
            FrameworkElement? content = result switch
            {
                BitmapSource picture => PicturePreview(picture),
                string text => TextPreview(text),
                _ => null
            };
            if (content is null)
            {
                Say(Message("FilePreviewUnavailable"));
                return;
            }
            AutomationProperties.SetName(content, file.Name);
            Body.Child = content;
            // The button that was pressed is gone: the focus goes to what it loaded.
            if (clicked) content.Focus();
            if (file.Kind == FileKind.Pdf && result is BitmapSource)
                _heading.Text = file.Name + " · " + UiText.Get("FilePreviewFirstPage");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        // A hostile or damaged file can make the decoders throw almost anything; none of it may take the dock down.
        catch (Exception ex)
        {
            AppLog.Write("File preview: " + ex.GetType().Name);
            if (!token.IsCancellationRequested) Say(Message("FilePreviewUnavailable"));
        }
    }

    /// <summary>What <see cref="Read"/> gives when the opened file is elsewhere and nothing of it was read.</summary>
    internal static readonly object Elsewhere = new();

    internal static async Task<object?> Read(PreviewFile file, bool clicked, CancellationToken token)
    {
        if (file.Kind is not (FileKind.Text or FileKind.Image or FileKind.Pdf)) return null;

        await using var stream = Open(file.Path);
        // The path was judged before it was opened, and a link in it can have been changed since. What is read is this stream,
        // so this is what is judged; nothing of it is read before.
        if (!clicked && LeadsElsewhere(stream)) return Elsewhere;
        if (file.Kind == FileKind.Text)
        {
            using var reader = new StreamReader(stream);
            var chars = new char[TextLimit + 1];
            var count = await reader.ReadBlockAsync(chars.AsMemory(), token);
            return new string(chars, 0, Math.Min(count, TextLimit)) + (count > TextLimit ? Environment.NewLine + "…" : "");
        }

        // Read into memory first, so that closing the window also stops a slow share. The cap holds if the file grows meanwhile.
        if (stream.Length > ByteLimit) return null;
        using var bytes = new MemoryStream();
        var buffer = new byte[81_920];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (bytes.Length + read > ByteLimit) return null;
            bytes.Write(buffer, 0, read);
        }
        bytes.Position = 0;
        return file.Kind == FileKind.Pdf ? await FirstPage(bytes, token) : Bitmap(bytes);
    }

    /// <summary>True when the open file is on a share or a mapped drive, is online only, or Windows cannot say where it is.</summary>
    private static bool LeadsElsewhere(FileStream file)
    {
        if ((File.GetAttributes(file.SafeFileHandle) & OnlineOnly) != 0) return true;
        var path = new char[32_768];
        var length = GetFinalPathNameByHandle(file.SafeFileHandle, path, path.Length, 0 /* normalized, with a drive letter */);
        return length <= 0 || length >= path.Length || !IsOnADrive(new string(path, 0, length));
    }

    /// <summary>Windows names an open file on a disk of this PC "\\?\C:\..."; a share, also a mapped one, "\\?\UNC\...".</summary>
    internal static bool IsOnADrive(string finalPath) =>
        finalPath.Length > 6 && finalPath.StartsWith(@"\\?\", StringComparison.Ordinal) && finalPath[5] == ':';

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern int GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, [System.Runtime.InteropServices.Out] char[] path, int size, int flags);

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, useAsync: true);

    private static async Task<BitmapSource?> FirstPage(Stream pdf, CancellationToken token)
    {
        using var source = pdf.AsRandomAccessStream();
        var document = await PdfDocument.LoadFromStreamAsync(source).AsTask(token);
        if (document.PageCount == 0) return null;
        using var page = document.GetPage(0);
        using var output = new InMemoryRandomAccessStream();
        var scale = ImageEdge / Math.Max(page.Size.Width, page.Size.Height);
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Clamp(page.Size.Width * scale, 1, ImageEdge),
            DestinationHeight = (uint)Math.Clamp(page.Size.Height * scale, 1, ImageEdge)
        };
        await page.RenderToStreamAsync(output, options).AsTask(token);
        output.Seek(0);
        using var raster = output.AsStreamForRead();
        return Bitmap(raster);
    }

    private static BitmapSource? Bitmap(Stream stream)
    {
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        var (width, height) = (frame.PixelWidth, frame.PixelHeight);
        if (width <= 0 || height <= 0 || (long)width * height > PixelLimit) return null;
        var turn = ExifTurn(frame);
        stream.Position = 0;
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.StreamSource = stream;
        picture.CacheOption = BitmapCacheOption.OnLoad;
        if (Math.Max(width, height) > ImageEdge)
        {
            if (width >= height) picture.DecodePixelWidth = ImageEdge;
            else picture.DecodePixelHeight = ImageEdge;
        }
        picture.Rotation = turn;
        picture.EndInit();
        picture.Freeze();
        return picture;
    }

    /// <summary>A phone stores a portrait photo lying down and says in its EXIF how to turn it.</summary>
    private static Rotation ExifTurn(BitmapFrame frame)
    {
        try
        {
            return (frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") switch
            {
                (ushort)3 => Rotation.Rotate180,
                (ushort)6 => Rotation.Rotate90,
                (ushort)8 => Rotation.Rotate270,
                _ => Rotation.Rotate0
            };
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return Rotation.Rotate0; // a format with no such place, or damaged tags: the picture is still shown
        }
    }

    private static Image PicturePreview(BitmapSource source)
    {
        var picture = new Image { Source = source, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Focusable = true };
        picture.SetResourceReference(FocusVisualStyleProperty, SystemParameters.FocusVisualStyleKey);
        return picture;
    }

    private static FrameworkElement TextPreview(string value)
    {
        var box = new TextBox
        {
            Text = value, IsReadOnly = true, IsReadOnlyCaretVisible = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"),
            FontSize = 13, Padding = new Thickness(10), BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        box.SetResourceReference(ForegroundProperty, "TextPrimary");
        return box;
    }

    private static TextBlock Message(string key)
    {
        var message = Ui.Text(key.Length == 0 ? "" : UiText.Get(key), 14, brushKey: "TextSecondary");
        message.TextWrapping = TextWrapping.Wrap;
        message.TextAlignment = TextAlignment.Center;
        message.HorizontalAlignment = HorizontalAlignment.Center;
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        return message;
    }

    private void Say(TextBlock message)
    {
        Body.Child = message;
        Announce(message);
    }

    /// <summary>A screen reader hears a message only when told, and only once it is in the tree.</summary>
    private static void Announce(TextBlock message) =>
        UIElementAutomationPeer.CreatePeerForElement(message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    private void AskFirst()
    {
        var button = new Button
        {
            Content = UiText.Get("FilePreviewLoad"), Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(0, 14, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        UseStyle(button, "WidgetPillButton");
        button.Click += (_, _) => Pending = Load(clicked: true);
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var message = Message("FilePreviewRemote");
        panel.Children.Add(message);
        panel.Children.Add(button);
        Body.Child = panel;
        Announce(message);
    }

    private void ShowMedia(PreviewFile file)
    {
        var media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform };
        media.MediaFailed += (_, _) =>
        {
            if (!ReferenceEquals(_media, media)) return;
            StopPreview();
            Say(Message("FilePreviewUnavailable"));
        };
        media.MediaEnded += (_, _) =>
        {
            if (!ReferenceEquals(_media, media)) return;
            SetPlayback(false);
            media.Position = TimeSpan.Zero;
        };
        _media = media;
        // Nothing is opened before Play: stepping through files stays silent, and the player never sees a file nobody asked for.
        Body.Child = new Grid { Children = { Message(file.Kind == FileKind.Audio ? "FilePreviewAudio" : ""), media } };
        SetPlayLabel(false);
        Play.Visibility = Visibility.Visible;
    }

    private async Task TogglePlayback()
    {
        if (_media is not { } media) return;
        if (media.Source is null)
        {
            var path = _files[_index].Path;
            bool safe;
            try { safe = await Task.Run(() => IsMediaData(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { safe = false; }
            if (!ReferenceEquals(_media, media) || media.Source is not null) return;
            if (!safe)
            {
                StopPreview();
                Say(Message("FilePreviewUnavailable"));
                return;
            }
            media.Source = new Uri(path, UriKind.Absolute);
        }
        SetPlayback(!_playing);
    }

    /// <summary>
    /// The Windows player follows addresses in a playlist whatever the file is called, so only the first bytes of the offered
    /// sound and video formats pass: everything else is refused.
    /// </summary>
    internal static bool IsMediaData(string path)
    {
        using var stream = Open(path);
        Span<byte> head = stackalloc byte[8];
        head = head[..stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
        // MPEG and AAC frames begin with eleven set bits; FF FE is the mark of a UTF-16 text.
        if (head.Length > 1 && head[0] == 0xFF && head[1] >= 0xE0 && head[1] != 0xFE) return true;
        if (head.StartsWith("RIFF"u8) || head.StartsWith("ID3"u8) || head.StartsWith("fLaC"u8) || head.StartsWith((ReadOnlySpan<byte>)[0x30, 0x26, 0xB2, 0x75]))
            return true;
        // MP4 and QuickTime: the size of the first box, then its type. A size begins with a byte no line of text has.
        if (head.Length < 8 || head[0] >= 0x09) return false;
        var box = head[4..];
        return box.SequenceEqual("ftyp"u8) || box.SequenceEqual("moov"u8) || box.SequenceEqual("mdat"u8)
               || box.SequenceEqual("wide"u8) || box.SequenceEqual("free"u8) || box.SequenceEqual("skip"u8);
    }

    private void SetPlayback(bool play)
    {
        if (_media is null) return;
        if (play) _media.Play();
        else _media.Pause();
        _playing = play;
        SetPlayLabel(play);
    }

    private void SetPlayLabel(bool playing)
    {
        var text = UiText.Get(playing ? "FilePreviewPause" : "FilePreviewPlay");
        Play.Content = text;
        AutomationProperties.SetName(Play, text);
    }
}
