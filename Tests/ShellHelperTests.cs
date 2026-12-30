using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Op = Dockhaven.Services.ShellHelper.Op;

namespace Dockhaven.Tests;

/// <summary>The real dockhaven-shell.exe: what it draws, and what happens when a shell add-on crashes or hangs it.</summary>
[Collection(Timed.Name)]
public class ShellHelperTests
{
    private static readonly string Notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
    private const string Broken = @"C:\Dockhaven tests\broken.txt";

    private static ShellHelper New(double seconds = 20, int idle = 60_000, bool generic = true) =>
        new(ShellHelper.DefaultPath, TimeSpan.FromSeconds(seconds), idle, generic);

    [Fact]
    public void TheIconOfNotepadIsTheOneReadInProcessBefore() => Sta.Run(() =>
    {
        var old = InProcess(Notepad);
        using var helper = New();
        var image = helper.Send(Op.FileIcon, Notepad);

        Assert.NotNull(image);
        Assert.Equal((old.PixelWidth, old.PixelHeight), (image.PixelWidth, image.PixelHeight));
        var (before, after) = (Pixels(old), Pixels(image));
        Assert.Contains(after.Where((_, i) => i % 4 == 3), alpha => alpha > 200); // not blank
        Assert.All(before.Zip(after), pair => Assert.InRange(pair.First - pair.Second, -3, 3));
        Assert.True(image.IsFrozen);
    });

    [Fact]
    public void ACrashKillsTheHelperOnlyAndTheNextRequestStartsAnother() => Sta.Run(() =>
    {
        using var helper = New();
        Assert.NotNull(helper.Send(Op.FileIcon, Notepad));
        var first = helper.ProcessId!.Value;

        var shown = helper.Send(Op.Crash, Broken);

        Assert.Equal(Pixels(helper.Generic(Broken)!), Pixels(shown!));
        Assert.True(Gone(first));
        Assert.NotNull(helper.Send(Op.FileIcon, Notepad));
        Assert.NotEqual(first, helper.ProcessId);
    });

    [Fact]
    public void AHangIsCutOffAndTheHelperIsKilled() => Sta.Run(() =>
    {
        using var helper = New(seconds: 2);
        Assert.NotNull(helper.Send(Op.FileIcon, Notepad));
        var first = helper.ProcessId!.Value;
        var clock = Stopwatch.StartNew();

        var shown = helper.Send(Op.Hang, Broken);

        Assert.InRange(clock.Elapsed.TotalSeconds, 1.5, 15);
        Assert.Equal(Pixels(helper.Generic(Broken)!), Pixels(shown!));
        Assert.True(Gone(first));
        Assert.NotNull(helper.Send(Op.FileIcon, Notepad));
    });

    [Fact]
    public void AFileThatBrokeTheHelperIsNotAskedAgain() => Sta.Run(() =>
    {
        using var helper = New();
        helper.Send(Op.Crash, Broken);

        var again = helper.Send(Op.FileKind, Broken);

        Assert.Equal(Pixels(helper.Generic(Broken)!), Pixels(again!));
        Assert.Null(helper.ProcessId); // no helper was started for it
    });

    [Fact]
    public void AnIdleHelperExitsAndComesBackOnDemand() => Sta.Run(() =>
    {
        using var helper = New(idle: 500);
        Assert.NotNull(helper.Send(Op.FileIcon, Notepad));
        var first = helper.ProcessId!.Value;
        using (var process = Process.GetProcessById(first)) Assert.True(process.WaitForExit(10_000));

        Assert.NotNull(helper.Send(Op.FileIcon, Notepad));
        Assert.NotEqual(first, helper.ProcessId);
    });

    [Fact]
    public void KindsShellNamesAndImagesComeFromTheHelper() => Sta.Run(() =>
    {
        using var helper = New(generic: false);
        Assert.NotNull(helper.Send(Op.FileKind, "x.txt"));
        Assert.NotNull(helper.Send(Op.FolderKind, "x"));
        Assert.NotNull(helper.Send(Op.NameIcon, "shell:MyComputerFolder"));
        var image = helper.Send(Op.Image, Notepad, 64, 0x4 /* icon only */);
        Assert.Equal((64, 64), (image!.PixelWidth, image.PixelHeight));
        Assert.Null(helper.Send(Op.FileIcon, @"C:\Dockhaven tests\no such file.xyz")); // no picture is not a failure
        Assert.Null(helper.Send(Op.Crash, Broken));                                   // no generic picture for previews
    });

    [Fact]
    public async Task ThePreviewPictureOfAWallpaperIsMadeByTheHelper()
    {
        var source = Path.Combine(Path.GetTempPath(), $"dockhaven-picture-{Guid.NewGuid():N}.png");
        var id = Guid.NewGuid().ToString("N");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(640, 320, 96, 96, PixelFormats.Bgr32, null,
            Enumerable.Repeat((byte)90, 640 * 320 * 4).ToArray(), 640 * 4)));
        using (var file = File.Create(source)) encoder.Save(file);
        try
        {
            var picture = await WallpaperProbe.ThumbnailAsync(source, id);

            Assert.NotNull(picture);
            using var stream = File.OpenRead(picture);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            Assert.Equal((360, 180), (frame.PixelWidth, frame.PixelHeight));
            Assert.NotNull(ShellHelper.Thumbnails.ProcessId); // not made in this process
        }
        finally
        {
            File.Delete(source);
            WallpaperProbe.DeleteThumbnail(id);
        }
    }

    /// <summary>The two callers that hold a shell item or an app id and not a file path.</summary>
    [Fact]
    public void AppAndJumpListIconsComeFromTheHelperToo() => Sta.Run(() =>
    {
        var app = NotificationApps.LoadIcon("Microsoft.Windows.Explorer", 256, exact: true);
        Assert.Equal(256, Math.Max(app!.PixelWidth, app.PixelHeight));

        var iid = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"); // IShellItem
        Assert.Equal(0, SHCreateItemFromParsingName(Notepad, 0, ref iid, out var pointer));
        using var item = new ShellComObject(pointer);
        var read = typeof(NativeJumpListSession).GetMethod("ReadIcon", BindingFlags.NonPublic | BindingFlags.Static)!;
        var icon = (BitmapSource?)read.Invoke(null, [item]);
        Assert.Equal((24, 24), (icon!.PixelWidth, icon.PixelHeight));
        Assert.Contains(Pixels(icon).Where((_, i) => i % 4 == 3), alpha => alpha > 200);
    });

    [Fact]
    public void TheHelperNamesItsProductAndVersion()
    {
        var info = FileVersionInfo.GetVersionInfo(ShellHelper.DefaultPath);
        var version = typeof(ShellHelper).Assembly.GetName().Version!.ToString(3);
        Assert.Equal(("Dockhaven", version), (info.ProductName, info.ProductVersion)); // SignPath signs nothing without
    }

    [Fact]
    public void AMissingHelperShowsTheGenericIcon() => Sta.Run(() =>
    {
        using var helper = new ShellHelper(Path.Combine(AppContext.BaseDirectory, "not there.exe"), TimeSpan.FromSeconds(2));
        Assert.Equal(Pixels(helper.Generic(Notepad)!), Pixels(helper.Send(Op.FileIcon, Notepad)!));
    });

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0, 0, 1, 0, 0, 0 })]             // no width
    [InlineData(new byte[] { 0, 0xA0, 0x86, 1, 0, 1, 0, 0, 0 })]       // 100000 wide
    [InlineData(new byte[] { 0, 1, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF })] // a height that overflows
    [InlineData(new byte[] { 7 })]                                     // an unknown status
    public void AReplyWithAnImpossibleLengthIsRefused(byte[] reply) =>
        Assert.Throws<InvalidDataException>(() => ShellHelper.ReadReply(new MemoryStream(reply)));

    [Fact]
    public void ACutOffReplyIsRefused() =>
        Assert.Throws<EndOfStreamException>(() => ShellHelper.ReadReply(new MemoryStream([0, 2, 0, 0, 0, 2, 0, 0, 0, 1, 2, 3])));

    private static bool Gone(int id)
    {
        try { using var process = Process.GetProcessById(id); return process.WaitForExit(5000); }
        catch (ArgumentException) { return true; }
    }

    private static byte[] Pixels(BitmapSource image)
    {
        var converted = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
        return pixels;
    }

    private static BitmapSource InProcess(string path)
    {
        var info = new FileInfoW();
        Assert.NotEqual(0, SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<FileInfoW>(), 0x100 /* SHGFI_ICON */));
        try { return Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
        finally { DestroyIcon(info.Icon); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoW
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW")]
    private static extern nint SHGetFileInfo(string path, uint attributes, ref FileInfoW info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, ref Guid iid, out nint item);
}
