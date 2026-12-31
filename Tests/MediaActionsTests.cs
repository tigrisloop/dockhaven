using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Storage;
using Xunit;

namespace Dockhaven.Tests;

/// <summary>Quick actions on pictures and videos. Everything is generated here, in a temp folder of this test; the Recycle Bin is a subfolder.</summary>
[Collection("UiText")] // never beside the window's tests: cancelling all jobs would cancel theirs
public sealed class MediaActionsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dockhaven-media-").FullName;
    private readonly List<string> _recycled = [];

    public void Dispose() => Directory.Delete(_folder, true);

    private string In(string name) => Path.Combine(_folder, name);

    private string[] Names() => [.. Directory.GetFiles(_folder).Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)];

    private Task<bool> Bin(string path)
    {
        var bin = Directory.CreateDirectory(In("bin")).FullName;
        File.Move(path, Path.Combine(bin, Path.GetFileName(path)));
        _recycled.Add(path);
        return Task.FromResult(true);
    }

    private static Task<bool> Refuse(string path) => Task.FromResult(false);

    // ---- names --------------------------------------------------------------------------------

    [Fact]
    public void AFreeNameNeverTakesAFileThatIsThere()
    {
        Assert.Equal(In("a.jpg"), MediaOutput.FreeName(_folder, "a", ".jpg"));
        File.WriteAllText(In("a.jpg"), "x");
        Assert.Equal(In("a (2).jpg"), MediaOutput.FreeName(_folder, "a", ".jpg"));
        Directory.CreateDirectory(In("a (2).jpg"));
        Assert.Equal(In("a (3).jpg"), MediaOutput.FreeName(_folder, "a", ".jpg"));
    }

    // ---- writing ------------------------------------------------------------------------------

    private static Func<string, CancellationToken, Task> Writes(string text) => (path, _) => File.WriteAllTextAsync(path, text);

    [Fact]
    public async Task ACopyLeavesTheOriginalAndNoPartialFile()
    {
        File.WriteAllText(In("a.jpg"), "old");
        var made = await MediaOutput.WriteAsync(In("a.jpg"), ".jpg", replace: false, (path, token) =>
        {
            Assert.True(Dockhaven.Files.FileOperations.HasBackgroundWork); // an update of Dockhaven waits
            return Writes("new")(path, token);
        }, Bin, default);
        Assert.Equal(In("a (2).jpg"), made);
        Assert.Equal(["a (2).jpg", "a.jpg"], Names());
        Assert.Equal("old", File.ReadAllText(In("a.jpg")));
        Assert.Empty(_recycled);
    }

    [Fact]
    public async Task ReplaceWritesFirstThenRecyclesThenTakesTheName()
    {
        File.WriteAllText(In("a.jpg"), "old");
        var made = await MediaOutput.WriteAsync(In("a.jpg"), ".jpg", replace: true, Writes("new"), path =>
        {
            // When the original goes, the new file is already complete on disk.
            Assert.Contains(Directory.GetFiles(_folder), file => file != path && File.ReadAllText(file) == "new");
            return Bin(path);
        }, default);
        Assert.Equal(In("a.jpg"), made);
        Assert.Equal(["a.jpg"], Names());
        Assert.Equal("new", File.ReadAllText(made));
        Assert.Equal("old", File.ReadAllText(In(Path.Combine("bin", "a.jpg"))));
    }

    [Fact]
    public async Task ReplaceWithAnotherKindNeverOverwritesAThirdFile()
    {
        File.WriteAllText(In("a.jpg"), "old");
        File.WriteAllText(In("a.png"), "other");
        var made = await MediaOutput.WriteAsync(In("a.jpg"), ".png", replace: true, Writes("new"), Bin, default);
        Assert.Equal(In("a (2).png"), made);
        Assert.Equal(["a (2).png", "a.png"], Names());
        Assert.Equal("other", File.ReadAllText(In("a.png")));
    }

    [Fact]
    public async Task AnOriginalThatStaysIsNotReplacedAndTheNewFileGoes()
    {
        File.WriteAllText(In("a.jpg"), "old");
        var failed = await Assert.ThrowsAsync<MediaActionException>(() => MediaOutput.WriteAsync(In("a.jpg"), ".jpg", true, Writes("new"), Refuse, default));
        Assert.Equal("MediaKeptOriginal", failed.Key);
        Assert.Equal(["a.jpg"], Names());
        Assert.Equal("old", File.ReadAllText(In("a.jpg")));
    }

    [Fact]
    public async Task AFailureOrACancelLeavesNoHalfFile()
    {
        File.WriteAllText(In("a.jpg"), "old");
        await Assert.ThrowsAsync<IOException>(() => MediaOutput.WriteAsync(In("a.jpg"), ".jpg", true,
            async (path, _) => { await File.WriteAllTextAsync(path, "half"); throw new IOException("disk full"); }, Bin, default));
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MediaOutput.WriteAsync(In("a.jpg"), ".jpg", true,
            async (path, _) => { await File.WriteAllTextAsync(path, "half"); cancel.Cancel(); }, Bin, cancel.Token));
        Assert.Equal(["a.jpg"], Names());
        Assert.Equal("old", File.ReadAllText(In("a.jpg")));
        Assert.Empty(_recycled);
    }

    [Fact]
    public async Task QuittingCancelsARunningJobAndWaitsForItsUnfinishedFileToGo()
    {
        File.WriteAllText(In("a.jpg"), "old");
        var working = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20)); // the test ends also when quitting cancels nothing
        var job = MediaOutput.WriteAsync(In("a.jpg"), ".jpg", true, async (path, token) =>
        {
            await File.WriteAllTextAsync(path, "half", token);
            working.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        }, Bin, cancel.Token);
        await working.Task;

        MediaOutput.CancelAll(TimeSpan.FromSeconds(10));

        Assert.Equal(["a.jpg"], Names()); // gone by the time the wait is over
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job);
    }

    // ---- size maths ---------------------------------------------------------------------------

    [Theory]
    [InlineData(4000, 3000, 100, 0, 4000, 3000)]
    [InlineData(4000, 3000, 50, 0, 2000, 1500)]
    [InlineData(4000, 3000, 100, 1920, 1920, 1440)]
    [InlineData(3000, 4000, 100, 1920, 1440, 1920)]
    [InlineData(800, 600, 100, 1920, 800, 600)]     // never enlarged
    [InlineData(3, 1, 25, 0, 1, 1)]                 // never nothing
    [InlineData(10000, 1, 100, 100, 100, 1)]
    public void APictureSizeKeepsItsShape(int width, int height, int percent, int longest, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), ImageActions.Fit(width, height, percent, longest));

    [Theory]
    [InlineData(1920u, 1080u, 0, 1920u, 1080u)]
    [InlineData(1920u, 1080u, 720, 1280u, 720u)]
    [InlineData(1080u, 1920u, 720, 720u, 1280u)]    // upright video: the short side counts
    [InlineData(640u, 360u, 720, 640u, 360u)]       // never enlarged
    [InlineData(641u, 361u, 0, 640u, 360u)]         // encoders take even numbers only
    [InlineData(1920u, 1080u, 480, 854u, 480u)]
    public void AVideoSizeKeepsItsShapeAndIsEven(uint width, uint height, int limit, uint expectedWidth, uint expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), VideoActions.Fit(width, height, limit));

    [Theory]
    [InlineData("0", 0.0)]
    [InlineData("75", 75.0)]
    [InlineData("1:05", 65.0)]
    [InlineData(" 1:02:03.5 ", 3723.5)]
    [InlineData("٠:١٠", 10.0)]                       // Arabic-Indic digits
    public void ATimeIsReadAsMinutesAndSeconds(string text, double seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), VideoActions.ParseTime(text));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("1:60")]
    [InlineData("1::2")]
    [InlineData("1:2:3:4")]
    [InlineData("1,5")]
    [InlineData("999999999999")]
    public void AnythingElseIsNotATime(string text) => Assert.Null(VideoActions.ParseTime(text));

    [Fact]
    public void ATrimMustLieInsideTheVideo()
    {
        var length = TimeSpan.FromSeconds(10);
        Assert.Equal((TimeSpan.Zero, length), VideoActions.Range("", " ", length));
        Assert.Equal((TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8)), VideoActions.Range("2", "0:08", length));
        Assert.Null(VideoActions.Range("8", "2", length));
        Assert.Null(VideoActions.Range("5", "5", length));
        Assert.Null(VideoActions.Range("11", "", length));
        Assert.Null(VideoActions.Range("x", "", length));
        // The shown length is rounded: an end a little past it is the end.
        Assert.Equal((TimeSpan.Zero, length), VideoActions.Range("", "10.4", length));
    }

    [Theory]
    [InlineData(@"C:\x\a.PNG", true)]
    [InlineData(@"C:\x\a.mp4", true)]
    [InlineData(@"C:\x\a.webp", true)]
    [InlineData(@"C:\x\a.txt", false)]
    [InlineData(@"C:\x\a.exe", false)]
    [InlineData(@"a.png", false)]
    [InlineData(@"\\.\pipe\a.png", false)]
    [InlineData(@"\\?\C:\a.png", false)]
    [InlineData(null, false)]
    public void ActionsAreOfferedForPicturesAndVideosOnly(string? path, bool offered) => Assert.Equal(offered, MediaOutput.Offers(path));

    // ---- pictures -----------------------------------------------------------------------------

    private static ImageFormat Format(string extension) => ImageActions.Formats().Single(format => format.Extension == extension);

    /// <summary>Left half red, right half blue.</summary>
    private static BitmapSource TwoColours(int width, int height, byte alpha = 255)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                pixels[i] = (byte)(x < width / 2 ? 0 : 255);
                pixels[i + 2] = (byte)(x < width / 2 ? 255 : 0);
                pixels[i + 3] = alpha;
            }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
    }

    private string Picture(string name, BitmapEncoder encoder, BitmapSource source, BitmapMetadata? metadata = null)
    {
        encoder.Frames.Add(BitmapFrame.Create(source, null, metadata, null));
        using var file = File.Create(In(name));
        encoder.Save(file);
        return In(name);
    }

    private static (int Width, int Height, byte[] Pixels) Decode(string path)
    {
        using var file = File.OpenRead(path);
        var frame = BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
        return (bgra.PixelWidth, bgra.PixelHeight, pixels);
    }

    private static (byte Red, byte Green, byte Blue) At((int Width, int Height, byte[] Pixels) picture, int x, int y)
    {
        var i = (y * picture.Width + x) * 4;
        return (picture.Pixels[i + 2], picture.Pixels[i + 1], picture.Pixels[i]);
    }

    private static void Red((byte Red, byte Green, byte Blue) c) => Assert.True(c.Red > 180 && c.Blue < 80, c.ToString());
    private static void Blue((byte Red, byte Green, byte Blue) c) => Assert.True(c.Blue > 180 && c.Red < 80, c.ToString());

    private string SecretPhoto()
    {
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6); // turn a quarter clockwise to show it
        metadata.SetQuery("/app1/ifd/{ushort=271}", "SecretMaker");
        metadata.SetQuery("/app1/ifd/{ushort=272}", "SecretCamera");
        metadata.SetQuery("/app1/ifd/{ushort=270}", "SecretComment");
        metadata.SetQuery("/app1/ifd/gps/{ushort=1}", "N");
        metadata.SetQuery("/app1/ifd/gps/{ushort=2}", new ulong[] { (1UL << 32) | 33, (1UL << 32) | 20, (1UL << 32) | 5 });
        return Picture("photo.jpg", new JpegBitmapEncoder { QualityLevel = 95 }, TwoColours(64, 32), metadata);
    }

    [Theory]
    [InlineData(".jpg")]
    [InlineData(".png")]
    [InlineData(".tif")]
    public async Task APhotoIsTurnedUprightAndCarriesNoPlaceCameraOrComment(string extension)
    {
        var source = SecretPhoto();
        var before = File.ReadAllBytes(source);
        Assert.Contains("SecretCamera", Encoding.Latin1.GetString(before));   // the test would prove nothing otherwise
        Assert.Equal((ushort)6, Query(source, "/app1/ifd/{ushort=274}"));

        var made = await ImageActions.Save(source, new ImageOptions(Format(extension)), Bin, default);

        var bytes = Encoding.Latin1.GetString(File.ReadAllBytes(made));
        foreach (var secret in new[] { "SecretMaker", "SecretCamera", "SecretComment", "Exif\0", "ns.adobe.com" })
            Assert.DoesNotContain(secret, bytes);
        using (var file = File.OpenRead(made))
        {
            var metadata = BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].Metadata as BitmapMetadata;
            if (metadata is not null)
            {
                Assert.Null(metadata.CameraModel);
                Assert.Null(metadata.CameraManufacturer);
                Assert.Null(metadata.Comment);
                Assert.Null(metadata.DateTaken);
            }
        }
        var picture = Decode(made);
        Assert.Equal((32, 64), (picture.Width, picture.Height));
        Red(At(picture, 16, 8));
        Blue(At(picture, 16, 56));
        Assert.Equal(before, File.ReadAllBytes(source));
    }

    private static object? Query(string path, string query)
    {
        using var file = File.OpenRead(path);
        return (BitmapDecoder.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].Metadata as BitmapMetadata)?.GetQuery(query);
    }

    [Fact]
    public async Task ATurnedPhotoIsResizedAsItIsSeen()
    {
        var source = SecretPhoto();
        var info = await ImageActions.Info(source);
        Assert.Equal((32, 64, 1), (info.Width, info.Height, info.Frames));
        var picture = Decode(await ImageActions.Save(source, new ImageOptions(Format(".png"), Percent: 50), Bin, default));
        Assert.Equal((16, 32), (picture.Width, picture.Height));
        Red(At(picture, 8, 4));
        Blue(At(picture, 8, 28));
    }

    [Fact]
    public async Task SeeThroughTurnsWhiteWhereTheNewKindHasNone()
    {
        var source = Picture("clear.png", new PngBitmapEncoder(), TwoColours(16, 16, alpha: 0));
        var white = Decode(await ImageActions.Save(source, new ImageOptions(Format(".jpg")), Bin, default));
        var (red, green, blue) = At(white, 4, 4);
        Assert.True(red > 245 && green > 245 && blue > 245, $"{red} {green} {blue}");
        var clear = Decode(await ImageActions.Save(source, new ImageOptions(Format(".png")), Bin, default));
        Assert.Equal(0, clear.Pixels[3]);
    }

    [Fact]
    public async Task LowerQualityMakesASmallerFile()
    {
        var random = new Random(1);
        var pixels = new byte[200 * 200 * 4];
        random.NextBytes(pixels);
        var source = Picture("noise.bmp", new BmpBitmapEncoder(), BitmapSource.Create(200, 200, 96, 96, PixelFormats.Bgr32, null, pixels, 800));
        var high = await ImageActions.Save(source, new ImageOptions(Format(".jpg"), Quality: 0.92), Bin, default);
        var small = await ImageActions.Save(source, new ImageOptions(Format(".jpg"), Quality: 0.5), Bin, default);
        Assert.True(new FileInfo(small).Length < new FileInfo(high).Length * 0.8, $"{new FileInfo(small).Length} {new FileInfo(high).Length}");
    }

    [Fact]
    public void OnlyKindsWindowsCanWriteAreOffered()
    {
        var offered = ImageActions.Formats().Select(format => format.Extension).ToList();
        foreach (var expected in new[] { ".jpg", ".png", ".bmp", ".gif", ".tif", ".jxr" }) Assert.Contains(expected, offered);
        Assert.DoesNotContain(".webp", offered);
        Assert.Equal(offered.Count, offered.Distinct().Count());
    }

    [Fact]
    public async Task EveryOfferedKindCanBeWritten()
    {
        var source = Picture("a.png", new PngBitmapEncoder(), TwoColours(32, 32));
        foreach (var format in ImageActions.Formats().Where(format => format.Extension != ".heic")) // HEIC also needs a video codec of the Store
        {
            var made = await ImageActions.Save(source, new ImageOptions(format), Bin, default);
            Assert.True(new FileInfo(made).Length > 0, format.Name);
        }
    }

    [Fact]
    public async Task OwnExtensionSpellingIsKeptWhenReplacing()
    {
        var source = Picture("a.jpeg", new JpegBitmapEncoder(), TwoColours(32, 32));
        var made = await ImageActions.Save(source, new ImageOptions(Format(".jpg"), Percent: 50, Replace: true), Bin, default);
        Assert.Equal(source, made);
        Assert.Equal(16, Decode(made).Width);
        Assert.Equal([source], _recycled);
    }

    [Fact]
    public async Task APictureWithSeveralFramesIsNeverReplaced()
    {
        var encoder = new GifBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(TwoColours(8, 8)));
        var source = Picture("moving.gif", encoder, TwoColours(8, 8));
        var before = File.ReadAllBytes(source);
        Assert.Equal(2, (await ImageActions.Info(source)).Frames);
        var refused = await Assert.ThrowsAsync<MediaActionException>(() => ImageActions.Save(source, new ImageOptions(Format(".gif"), Replace: true), Bin, default));
        Assert.Equal("MediaSeveralFrames", refused.Key);
        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.Equal(["moving.gif"], Names());
        await ImageActions.Save(source, new ImageOptions(Format(".png")), Bin, default); // a copy of the first frame is fine
        Assert.Equal(["moving.gif", "moving.png"], Names());
    }

    [Fact]
    public async Task ADamagedOrTooLargePictureLeavesNothingBehind()
    {
        File.WriteAllText(In("broken.jpg"), "not a picture");
        // A small file with more than 100 million pixels.
        Picture("huge.png", new PngBitmapEncoder(), BitmapSource.Create(10_001, 10_001, 96, 96, PixelFormats.BlackWhite, null, new byte[1251 * 10_001], 1251));
        using (var heavy = File.Create(In("heavy.png"))) heavy.SetLength(64L * 1024 * 1024 + 1);

        foreach (var (name, key) in new[] { ("broken.jpg", "MediaCannotRead"), ("huge.png", "MediaTooLarge"), ("heavy.png", "MediaTooLarge") })
        {
            var refused = await Assert.ThrowsAsync<MediaActionException>(() => ImageActions.Save(In(name), new ImageOptions(Format(".png"), Replace: true), Bin, default));
            Assert.Equal(key, refused.Key);
        }
        Assert.Equal(["broken.jpg", "heavy.png", "huge.png"], Names());
        Assert.Empty(_recycled);
    }

    [Fact]
    public async Task ACancelledPictureJobLeavesOnlyTheOriginal()
    {
        var source = Picture("a.png", new PngBitmapEncoder(), TwoColours(32, 32));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ImageActions.Save(source, new ImageOptions(Format(".jpg"), Replace: true), Bin, cancel.Token));
        Assert.Equal(["a.png"], Names());
    }

    // ---- videos -------------------------------------------------------------------------------

    /// <summary>A plain colour, 320 x 240, made by Windows itself.</summary>
    private Task<string> Video(string name, double seconds, bool sideways = false) => MakeVideo(_folder, name, seconds, sideways);

    internal static async Task<string> MakeVideo(string into, string name, double seconds, bool sideways = false)
    {
        var composition = new MediaComposition();
        composition.Clips.Add(MediaClip.CreateFromColor(Windows.UI.Color.FromArgb(255, 200, 30, 30), TimeSpan.FromSeconds(seconds)));
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Vga);
        (profile.Video.Width, profile.Video.Height) = (320, 240);
        // How a phone stores an upright video: lying down, with a quarter turn noted beside it (MF_MT_VIDEO_ROTATION).
        if (sideways) profile.Video.Properties[new Guid("c380465d-2271-428c-9b83-ecea3b4a85c1")] = 90u;
        var folder = await StorageFolder.GetFolderFromPathAsync(into);
        var file = await folder.CreateFileAsync(name);
        await composition.RenderToFileAsync(file, MediaTrimmingPreference.Precise, profile);
        return file.Path;
    }

    [Theory]
    [InlineData(".mp4")]
    [InlineData(".wmv")]
    public async Task AVideoIsConverted(string extension)
    {
        var source = await Video("clip.mp4", 2);
        var before = File.ReadAllBytes(source);
        var info = await VideoActions.Info(source);
        Assert.Equal((320u, 240u), (info.Width, info.Height));
        Assert.InRange(info.Duration.TotalSeconds, 1.8, 2.3);

        var made = await VideoActions.Save(source, new VideoOptions(VideoActions.Formats.Single(f => f.Extension == extension), Limit: 720), null, Bin, default);

        Assert.Equal(extension, Path.GetExtension(made));
        var result = await VideoActions.Info(made);
        Assert.Equal((320u, 240u), (result.Width, result.Height));
        Assert.InRange(result.Duration.TotalSeconds, 1.8, 2.3);
        Assert.Equal(before, File.ReadAllBytes(source));
        Assert.DoesNotContain(Names(), name => name.Contains(".partial", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AVideoIsTrimmedAndMadeSmaller()
    {
        var source = await Video("clip.mp4", 3);
        var progress = new List<double>();
        var made = await VideoActions.Save(source,
            new VideoOptions(VideoActions.Formats[0], Limit: 120, Start: TimeSpan.FromSeconds(1), End: TimeSpan.FromSeconds(2), Replace: true),
            new Steps(progress.Add), Bin, default);
        Assert.Equal(source, made);
        var result = await VideoActions.Info(made);
        Assert.Equal((160u, 120u), (result.Width, result.Height));
        Assert.InRange(result.Duration.TotalSeconds, 0.8, 1.3);
        Assert.Equal([source], _recycled);
        Assert.Equal(["clip.mp4"], Names());

        // Once more on the file that took the name: its new length and size count, not the old ones.
        File.Delete(In(Path.Combine("bin", "clip.mp4")));
        await VideoActions.Save(source, new VideoOptions(VideoActions.Formats[0], Start: TimeSpan.FromSeconds(0.5), Replace: true), null, Bin, default);
        var copy = In("copy.mp4"); // read under a new name: what is really in the file
        File.Copy(source, copy);
        var again = await VideoActions.Info(copy);
        Assert.Equal((160u, 120u), (again.Width, again.Height));
        Assert.InRange(again.Duration.TotalSeconds, 0.3, 0.8);
    }

    private static readonly string[] Personal = ["System.Title", "System.Author", "System.Music.Artist", "System.Comment",
        "System.Music.AlbumTitle", "System.Copyright", "System.Keywords"];

    /// <summary>3 February 2001, as an MP4 counts: seconds since 1904.</summary>
    private static readonly uint Recorded = (uint)(new DateTime(2001, 2, 3) - new DateTime(1904, 1, 1)).TotalSeconds;

    /// <summary>Where the boxes that carry a creation time begin (their type, four bytes).</summary>
    private static IEnumerable<int> Boxes(byte[] mp4) =>
        from i in Enumerable.Range(0, Math.Max(0, mp4.Length - 16))
        where Encoding.ASCII.GetString(mp4, i, 4) is "mvhd" or "tkhd" or "mdhd" && mp4[i + 4] == 0
        select i;

    /// <summary>Writes an old recording date and a phone's place tag into an MP4, byte by byte.</summary>
    private static void Stamp(string path)
    {
        var bytes = File.ReadAllBytes(path);
        foreach (var box in Boxes(bytes))
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(box + 8), Recorded);
        var moov = 0;
        for (var at = 0; at + 8 <= bytes.Length; at += (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at)))
            if (Encoding.ASCII.GetString(bytes, at + 4, 4) == "moov") moov = at;
        var size = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(moov));
        Assert.Equal(bytes.Length, moov + size); // at the end, so growing it moves no picture data
        var place = Encoding.ASCII.GetBytes("+33.3333+044.4444/");
        byte[] Box(byte[] type, byte[] content)
        {
            var box = new byte[8 + content.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
            type.CopyTo(box, 4);
            content.CopyTo(box, 8);
            return box;
        }
        var tag = Box([.. "udta"u8], Box([0xA9, .. "xyz"u8], [0, (byte)place.Length, 0x15, 0xC7, .. place]));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(moov), (uint)(size + tag.Length));
        File.WriteAllBytes(path, [.. bytes, .. tag]);
    }

    private static async Task<IDictionary<string, object>> Details(string path) =>
        await (await StorageFile.GetFileFromPathAsync(path)).Properties.RetrievePropertiesAsync([.. Personal, "System.Media.DateEncoded"]);

    [Theory]
    [InlineData(".mp4", false)]
    [InlineData(".mp4", true)]
    [InlineData(".wmv", false)]
    [InlineData(".wmv", true)]
    public async Task AVideoKeepsNoTitleNamesCommentOrRecordingDate(string extension, bool trim)
    {
        var source = await Video("clip.mp4", 2);
        var file = await StorageFile.GetFileFromPathAsync(source);
        foreach (var name in Personal)
        {
            object value = name is "System.Author" or "System.Music.Artist" or "System.Keywords" ? new[] { "SecretWords" } : "SecretWords";
            try { await file.Properties.SavePropertiesAsync([new KeyValuePair<string, object>(name, value)]); }
            catch (Exception) when (name != "System.Title") { } // not every one can be written to a video
        }
        Stamp(source); // Windows lets no program write these two
        var before = await Details(source);
        Assert.Equal("SecretWords", before["System.Title"]); // the test would prove nothing otherwise
        Assert.Equal(2001, ((DateTimeOffset)before["System.Media.DateEncoded"]).Year);
        Assert.Contains("+33.3333", Encoding.Latin1.GetString(File.ReadAllBytes(source)));

        var made = await VideoActions.Save(source, new VideoOptions(VideoActions.Formats.Single(f => f.Extension == extension),
            Start: TimeSpan.FromSeconds(trim ? 0.5 : 0)), null, Bin, default);

        var details = await Details(made);
        foreach (var name in Personal)
            Assert.True(!details.TryGetValue(name, out var value) || value is null or "" or string[] { Length: 0 }, $"{name}: {value}");
        Assert.True(!details.TryGetValue("System.Media.DateEncoded", out var date) || date is not DateTimeOffset { Year: 2001 }, $"date: {date}");
        var bytes = File.ReadAllBytes(made);
        Assert.DoesNotContain("SecretWords", Encoding.Latin1.GetString(bytes));
        Assert.DoesNotContain("+33.3333", Encoding.Latin1.GetString(bytes));
        Assert.DoesNotContain("+33.3333", Encoding.Unicode.GetString(bytes));
        Assert.DoesNotContain("+33.3333", Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1));
        Assert.DoesNotContain(Boxes(bytes), box => BitConverter.ToUInt32(bytes.AsSpan(box + 8, 4).ToArray().Reverse().ToArray()) == Recorded);
        Assert.DoesNotContain("SecretWords", Encoding.Unicode.GetString(bytes));
        Assert.DoesNotContain("SecretWords", Encoding.Unicode.GetString(bytes, 1, bytes.Length - 1));
    }

    [Fact]
    public async Task ATrimCountsTheVideoThatIsThereNotOneThatHadTheNameBefore()
    {
        var source = await Video("clip.mp4", 2);
        var first = await VideoActions.Save(source, new VideoOptions(VideoActions.Formats[0], End: TimeSpan.FromSeconds(1)), null, Bin, default);
        File.Delete(first);
        File.Delete(source);
        await Video("clip.mp4", 8); // another video under the same name

        var made = await VideoActions.Save(source,
            new VideoOptions(VideoActions.Formats[0], Start: TimeSpan.FromSeconds(5), End: TimeSpan.FromSeconds(7)), null, Bin, default);

        var copy = In("copy.mp4"); // read under a new name: what is really in the file
        File.Copy(made, copy);
        Assert.InRange((await VideoActions.Info(copy)).Duration.TotalSeconds, 1.8, 2.3);
    }

    private sealed class Steps(Action<double> step) : IProgress<double>
    {
        public void Report(double value) => step(value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledVideoJobLeavesOnlyTheOriginal(bool trim)
    {
        var source = await Video("clip.mp4", 30);
        var before = File.ReadAllBytes(source);
        using var cancel = new CancellationTokenSource();
        var working = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new VideoOptions(VideoActions.Formats[0], End: trim ? TimeSpan.FromSeconds(25) : null, Replace: true);
        // The encoder is held in its progress report until the cancel is asked for, so it cannot finish first.
        var job = VideoActions.Save(source, options, new Steps(_ => { working.TrySetResult(); cancel.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10)); }), Bin, cancel.Token);
        // Cancelled while the encoder is at work. Never from inside its progress report: Windows' Cancel waits for that to return.
        await Task.WhenAny(working.Task, job);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(["clip.mp4"], Names());
        Assert.Equal(before, File.ReadAllBytes(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASidewaysPhoneVideoStaysUprightWithoutBars(bool trim)
    {
        var source = await Video("phone.mp4", 2, sideways: true);
        var info = await VideoActions.Info(source);
        Assert.Equal((240u, 320u), (info.Width, info.Height));
        var made = await VideoActions.Save(source, new VideoOptions(VideoActions.Formats[0], Start: TimeSpan.FromSeconds(trim ? 0.5 : 0)), null, Bin, default);
        var result = await VideoActions.Info(made);
        Assert.Equal((240u, 320u), (result.Width, result.Height));
        // Black bars would show in a corner: the whole frame must be the red of the source.
        var composition = new MediaComposition();
        composition.Clips.Add(await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(made)));
        var shot = await composition.GetThumbnailAsync(TimeSpan.FromSeconds(0.5), 0, 0, VideoFramePrecision.NearestFrame);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(shot);
        var pixels = (await decoder.GetPixelDataAsync()).DetachPixelData();
        int width = (int)decoder.PixelWidth, height = (int)decoder.PixelHeight;
        foreach (var (x, y) in new[] { (2, 2), (width - 3, 2), (2, height - 3), (width - 3, height - 3) })
        {
            var i = (y * width + x) * 4;
            Assert.True(pixels[i] + pixels[i + 1] + pixels[i + 2] > 100, $"black at {x},{y}");
        }
    }

    [Fact]
    public async Task AFileThatIsNoVideoIsRefused()
    {
        File.WriteAllText(In("fake.mp4"), "not a video");
        var refused = await Assert.ThrowsAsync<MediaActionException>(() =>
            VideoActions.Save(In("fake.mp4"), new VideoOptions(VideoActions.Formats[0], Replace: true), null, Bin, default));
        Assert.Contains(refused.Key, new[] { "MediaCannotRead", "MediaCodecMissing" });
        Assert.Equal(["fake.mp4"], Names());
        Assert.Empty(_recycled);
    }
}
