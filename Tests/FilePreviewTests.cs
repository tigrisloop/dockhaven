using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Files;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>The window is never shown: tests call Load and read what it put into itself.</summary>
[Collection("UiText")]
public sealed class FilePreviewTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-preview-").FullName;

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(_folder)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_folder, true);
    }

    [Theory]
    [InlineData("a.PNG", (int)FileKind.Image)]
    [InlineData("a.pdf", (int)FileKind.Pdf)]
    [InlineData("a.cs", (int)FileKind.Text)]
    [InlineData("a.log", (int)FileKind.Text)]
    [InlineData("a.mp4", (int)FileKind.Video)]
    [InlineData("a.flac", (int)FileKind.Audio)]
    [InlineData("a.exe", (int)FileKind.Other)]
    [InlineData("noextension", (int)FileKind.Other)]
    public void KindFollowsTheExtension(string name, int kind) => Assert.Equal((FileKind)kind, FileKinds.Of(name));

    [Theory]
    [InlineData(@"\\dockhaven.invalid\share\a.txt")]
    [InlineData("//dockhaven.invalid/share/a.txt")]
    [InlineData(@"\\?\UNC\dockhaven.invalid\share\a.txt")]
    public void ANetworkPathNeedsAClick(string path) => Assert.True(FilePreviewWindow.NeedsClick(path));

    [Fact]
    public void AMappedDriveOrAnOnlineOnlyFileNeedsAClick()
    {
        var file = Write("a.txt", "x");
        Assert.False(FilePreviewWindow.NeedsClick(file));
        Assert.True(FilePreviewWindow.NeedsClick(file, _ => DriveType.Network));
        File.SetAttributes(file, FileAttributes.Offline);
        Assert.True(FilePreviewWindow.NeedsClick(file));
    }

    [Fact]
    public void ALinkThatLeadsToTheNetworkNeedsAClick()
    {
        var link = Path.Combine(_folder, "link.txt");
        try { File.CreateSymbolicLink(link, @"\\dockhaven.invalid\share\a.txt"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; } // no right to make links here
        Assert.True(FilePreviewWindow.NeedsClick(link));
        File.Delete(link);
    }

    [Fact]
    public void AFolderLinkIsReadAndItsTargetJudgedAsWell()
    {
        var real = Directory.CreateDirectory(Path.Combine(_folder, "real")).FullName;
        File.WriteAllText(Path.Combine(real, "a.txt"), "x");
        var junction = Path.Combine(_folder, "junction");
        using (var make = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{real}\"")
               { CreateNoWindow = true, UseShellExecute = false })!)
            make.WaitForExit();
        try
        {
            var judged = 0;
            Assert.False(FilePreviewWindow.NeedsClick(Path.Combine(junction, "a.txt"), _ => { judged++; return DriveType.Fixed; }));
            Assert.Equal(2, judged); // once for the link's drive, once for the target's
        }
        finally { Directory.Delete(junction); }
    }

    [Fact]
    public void ShowsAPictureATextAndTheFirstPageOfAPdf() => Ui(async () =>
    {
        var png = Png("p.png", 4, 3);
        var text = Write("t.txt", new string('a', 20_000));
        var pdf = Pdf("d.pdf", "0 0 180 240");

        Assert.Equal(4, Assert.IsType<BitmapImage>(Assert.IsType<Image>(await Body(png)).Source).PixelWidth);
        var shown = Assert.IsType<TextBox>(await Body(text)).Text;
        Assert.StartsWith(new string('a', 16_384), shown);
        Assert.True(shown.Length < 16_400, "the text is cut off");
        Assert.True(Assert.IsAssignableFrom<BitmapSource>(Assert.IsType<Image>(await Body(pdf)).Source).PixelHeight > 100);
    });

    [Fact]
    public void AHostileFileOnlySaysThereIsNoPreview() => Ui(async () =>
    {
        foreach (var path in new[]
        {
            Write("broken.png", "not a picture"),
            Write("broken.pdf", "not a pdf"),
            Png("huge.png", 20_000, 20_000, headerOnly: true),
            Write("a.exe", "MZ"),
            Path.Combine(_folder, "missing.txt"),
            @"\\.\PhysicalDrive0",
        })
            Assert.IsType<TextBlock>(await Body(path));
    });

    [Fact]
    public void APdfWithAnAbsurdPageShapeStaysSmall() => Ui(async () =>
    {
        var body = await Body(Pdf("thin.pdf", "0 0 3 14000"));
        if (body is Image { Source: BitmapSource page }) Assert.True(page.PixelHeight <= 1_600 && page.PixelWidth <= 1_600);
        else Assert.IsType<TextBlock>(body);
    });


    /// <summary>
    /// The path is judged first and opened after. Here the file turns into an online-only one in between, as a swapped link would
    /// lead elsewhere: the opened file is judged again and nothing of it is read before a click.
    /// </summary>
    [Fact]
    public async Task WhatWasOpenedIsJudgedBeforeItIsRead()
    {
        var file = new PreviewFile(Write("t.txt", "secret"));
        Assert.Equal("secret", await FilePreviewWindow.Read(file, clicked: false, default));

        File.SetAttributes(file.Path, FileAttributes.Offline);

        Assert.Same(FilePreviewWindow.Elsewhere, await FilePreviewWindow.Read(file, clicked: false, default));
        Assert.Equal("secret", await FilePreviewWindow.Read(file, clicked: true, default));
    }
    [Theory]
    [InlineData(@"\\?\C:\Users\a.txt", true)]
    [InlineData(@"\\?\UNC\dockhaven.invalid\share\a.txt", false)] // a mapped drive is named this way too
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\a.txt", false)]
    [InlineData("", false)]
    public void OnlyAPathOnADriveOfThisPcIsReadAtOnce(string finalPath, bool local) => Assert.Equal(local, FilePreviewWindow.IsOnADrive(finalPath));

    [Fact]
    public void ARemoteFileIsNotReadBeforeTheClick() => Ui(async () =>
    {
        var window = new FilePreviewWindow(null, [Write("t.txt", "secret")], drive: _ => DriveType.Network);
        await window.Load();
        var button = Assert.Single(Parts<Button>(window.Body));
        Assert.Empty(Parts<TextBox>(window.Body));

        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await window.Pending;
        Assert.Equal("secret", Assert.IsType<TextBox>(window.Body.Child).Text);
        window.Close();
    });

    [Fact]
    public void SoundIsNotOpenedBeforePlayAndClosingLetsEverythingGo() => Ui(async () =>
    {
        var window = new FilePreviewWindow(null, [Write("s.wav", "RIFF....WAVE")]);
        await window.Load();
        var media = Assert.Single(Parts<MediaElement>(window.Body));
        Assert.Null(media.Source);
        Assert.Equal(Visibility.Visible, window.Play.Visibility);

        window.Play.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await window.Pending;
        Assert.NotNull(media.Source);

        window.Close();
        Assert.Null(media.Source);
        Assert.Null(window.Body.Child);
    });

    [Fact]
    public void APlaylistDressedUpAsMusicIsNotPlayed() => Ui(async () =>
    {
        var window = new FilePreviewWindow(null, [Write("s.mp3", "<asx version=\"3.0\"><entry><ref href=\"http://example.invalid/\"/></entry></asx>")]);
        await window.Load();
        window.Play.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await window.Pending;
        Assert.IsType<TextBlock>(window.Body.Child);
        window.Close();
    });

    [Fact]
    public void ArrowsAreLeftToTheTextAndToAWindowWithOneFile() => Ui(async () =>
    {
        using var source = new HwndSource(new HwndSourceParameters("preview keys") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        bool Right(UIElement target)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Right) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(e);
            return e.Handled;
        }
        var one = new FilePreviewWindow(null, [Write("a.txt", "a")]);
        await one.Load();
        Assert.False(Right(one));
        Assert.True(Assert.IsType<TextBox>(one.Body.Child).IsReadOnlyCaretVisible);
        one.Close();

        var two = new FilePreviewWindow(null, [Write("a.txt", "a"), Write("b.txt", "b")]);
        await two.Load();
        var box = Assert.IsType<TextBox>(two.Body.Child);
        Assert.False(Right(box));
        Assert.Same(box, two.Body.Child);
        Assert.True(Right(two));
        await two.Pending;
        Assert.Equal("b", Assert.IsType<TextBox>(two.Body.Child).Text);
        two.Close();
    });

    [Fact]
    public void AScreenReaderIsToldTheMessagesAndTheNamesOfTheContent() => Ui(async () =>
    {
        var ask = new FilePreviewWindow(null, [Write("t.txt", "x")], drive: _ => DriveType.Network);
        await ask.Load();
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(Assert.Single(Parts<TextBlock>(ask.Body))));
        ask.Close();
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(Assert.IsType<TextBlock>(await Body(Write("a.exe", "MZ")))));
        Assert.Equal("t.txt", AutomationProperties.GetName(Assert.IsType<TextBox>(await Body(Write("t.txt", "x")))));
        Assert.Equal("p.png", AutomationProperties.GetName(Assert.IsType<Image>(await Body(Png("p.png", 4, 3)))));
    });

    [Theory]
    [InlineData("t.txt")]
    [InlineData("p.png")]
    [InlineData("s.wav")]
    public void TheFocusGoesToWhatAClickLoaded(string name) => Ui(async () =>
    {
        var path = name == "p.png" ? Png(name, 4, 3) : Write(name, "RIFF....WAVE");
        var window = new FilePreviewWindow(null, [path], drive: _ => DriveType.Network)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20_000, Top = -20_000, ShowActivated = false, ShowInTaskbar = false
        };
        window.Show();
        try
        {
            await window.Pending;
            await window.Load();
            Assert.Single(Parts<Button>(window.Body)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await window.Pending;
            var expected = name == "s.wav" ? window.Play : window.Body.Child;
            Assert.Same(expected, FocusManager.GetFocusedElement(window));
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(1, 4, 2)]
    [InlineData(3, 4, 2)]
    [InlineData(6, 2, 4)]
    [InlineData(8, 2, 4)]
    public void APhotoIsTurnedTheWayTheCameraSays(int orientation, int width, int height) => Ui(async () =>
    {
        var path = Path.Combine(_folder, "photo.jpg");
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)orientation);
        var encoder = new JpegBitmapEncoder();
        var pixels = BitmapSource.Create(4, 2, 96, 96, PixelFormats.Bgr24, null, new byte[24], 12);
        encoder.Frames.Add(BitmapFrame.Create(pixels, null, metadata, null));
        using (var output = File.Create(path)) encoder.Save(output);

        var picture = Assert.IsAssignableFrom<BitmapSource>(Assert.IsType<Image>(await Body(path)).Source);
        Assert.Equal((width, height), (picture.PixelWidth, picture.PixelHeight));
    });

    [Theory]
    [InlineData("49 44 33 04 00 00 00 00 00 00")]          // mp3 with an ID3 tag
    [InlineData("FF FB 90 64")]                            // mp3 frame
    [InlineData("FF F3 80 C4")]                            // MPEG-2 mp3 frame
    [InlineData("FF F1 50 80")]                            // aac
    [InlineData("52 49 46 46 24 00 00 00 57 41 56 45")]    // wav
    [InlineData("52 49 46 46 24 00 00 00 41 56 49 20")]    // avi
    [InlineData("66 4C 61 43 00 00 00 22")]                // flac
    [InlineData("30 26 B2 75 8E 66 CF 11")]                // wma, wmv
    [InlineData("00 00 00 20 66 74 79 70 4D 34 41 20")]    // m4a
    [InlineData("00 00 00 18 66 74 79 70 6D 70 34 32")]    // mp4, m4v
    [InlineData("00 00 00 14 66 74 79 70 71 74 20 20")]    // mov
    [InlineData("00 00 00 08 77 69 64 65 00 00 00 00")]    // old mov
    [InlineData("00 00 3A 10 6D 6F 6F 76")]
    [InlineData("01 2C 00 00 6D 64 61 74")]
    [InlineData("00 00 00 08 66 72 65 65")]
    [InlineData("00 00 00 08 73 6B 69 70")]
    public void RealSoundAndVideoBeginningsArePlayed(string hex) =>
        Assert.True(FilePreviewWindow.IsMediaData(Write("m.bin", Convert.FromHexString(hex.Replace(" ", "")))));

    [Theory]
    [InlineData("\\\\dockhaven.invalid\\share\\x.mp3")]
    [InlineData("file://dockhaven.invalid/share/x.mp3")]
    [InlineData("ftp://dockhaven.invalid/x.mp3")]
    [InlineData("track.mp3\r\n\\\\dockhaven.invalid\\share\\x.mp3")]
    [InlineData("\\\\abfree\\share\\x.mp3")]
    [InlineData("\r\n\r\nftyp.invalid")]
    [InlineData("")]
    public void AnAddressDressedUpAsMusicIsRefused(string text) =>
        Assert.False(FilePreviewWindow.IsMediaData(Write("s.mp3", Encoding.ASCII.GetBytes(text))));

    [Fact]
    public void AUtf16PlaylistIsNotTakenForASoundFrame() =>
        Assert.False(FilePreviewWindow.IsMediaData(Write("s.mp3", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("\\\\dockhaven.invalid\\x.mp3")])));

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private async Task<UIElement?> Body(string path)
    {
        var window = new FilePreviewWindow(null, [path]);
        await window.Load();
        var body = window.Body.Child;
        window.Close();
        return body;
    }

    private static IEnumerable<T> Parts<T>(object root)
    {
        if (root is T match) yield return match;
        if (root is not DependencyObject parent) yield break;
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
            foreach (var found in Parts<T>(child)) yield return found;
    }

    private static void Ui(Func<Task> body)
    {
        // The App is made on a thread that never pumps: pumping its dispatcher would run App.OnStartup, which starts the dock.
        Sta.Run(() => TestApplication.Ensure());
        Pumped(body);
    }

    private static void Pumped(Func<Task> body) => Sta.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var frame = new DispatcherFrame();
        var task = body();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    });

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private string Png(string name, int width, int height, bool headerOnly = false)
    {
        var path = Path.Combine(_folder, name);
        using var output = File.Create(path);
        var encoder = new PngBitmapEncoder();
        var (w, h) = headerOnly ? (1, 1) : (width, height);
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, new byte[w * h * 4], w * 4)));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        var bytes = buffer.ToArray();
        if (headerOnly)
        {
            // A tiny file whose header claims an enormous picture: IHDR width and height, then its CRC.
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
            var crc = 0xFFFFFFFFu;
            foreach (var value in bytes.AsSpan(12, 17))
            {
                crc ^= value;
                for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(29), ~crc);
        }
        output.Write(bytes);
        return path;
    }

    private string Pdf(string name, string box)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, PreviewPdf(box), Encoding.ASCII);
        return path;
    }

    private static string PreviewPdf(string box)
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [{box}] /Resources << >> >>"
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        foreach (var body in objects)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return pdf.ToString();
    }
}
