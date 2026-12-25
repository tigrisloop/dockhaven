using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class IcnsFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dh-icns-").FullName;

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(_folder)) File.Delete(file);
        Directory.Delete(_folder);
    }

    private static readonly Color Small = Colors.Red, Middle = Colors.Lime, Large = Colors.Blue;

    private static byte[] Png(int size, Color color)
    {
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, 255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static byte[] Block(string type, byte[] data, int? length = null)
    {
        var block = new byte[8 + data.Length];
        for (var i = 0; i < 4; i++) block[i] = (byte)type[i];
        BinaryPrimitives.WriteInt32BigEndian(block.AsSpan(4), length ?? block.Length);
        data.CopyTo(block, 8);
        return block;
    }

    private string Icns(params byte[][] blocks) => Save(Block("icns", blocks.SelectMany(b => b).ToArray()));

    private string Save(byte[] bytes)
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".icns");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static Color Pixel(BitmapSource image)
    {
        var pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new System.Windows.Int32Rect(0, 0, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private string ThreeSizes() => Icns(Block("ic09", Png(512, Large)), Block("icp4", Png(16, Small)), Block("ic07", Png(128, Middle)));

    [Theory]
    [InlineData(16, 0xFF0000)]
    [InlineData(100, 0x00FF00)]
    [InlineData(128, 0x00FF00)]
    [InlineData(129, 0x0000FF)]
    [InlineData(384, 0x0000FF)]
    public void TheSmallestPictureThatIsLargeEnoughIsUsed(int pixels, int rgb)
    {
        var image = CustomDockIcons.Read(ThreeSizes(), pixels)!;
        Assert.Equal(pixels, image.PixelWidth);
        Assert.Equal(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb), Pixel(image));
    }

    [Fact]
    public void TheLargestPictureIsUsedWhenNoneIsLargeEnough()
    {
        var image = CustomDockIcons.Read(Icns(Block("icp4", Png(16, Small)), Block("icp5", Png(32, Middle))), 384)!;
        Assert.Equal(Middle, Pixel(image));
        Assert.Equal(384, image.PixelWidth);
    }

    [Fact]
    public void Jpeg2000AndOldBlocksAreSkipped()
    {
        byte[] jp2 = [0, 0, 0, 12, (byte)'j', (byte)'P', 32, 32, 13, 10, 0x87, 10, .. new byte[64]];
        var path = Icns(Block("ic10", jp2), Block("it32", new byte[40]), Block("ic07", Png(128, Middle)));
        Assert.Equal(Middle, Pixel(CustomDockIcons.Read(path, 384)!));
        Assert.Null(CustomDockIcons.Problem(path));
    }

    [Fact]
    public void AFileWithoutAnyPngPictureIsRefusedWithItsOwnMessage()
    {
        byte[] jpeg2000 = [0xFF, 0x4F, 0xFF, 0x51, .. new byte[64]];
        var path = Icns(Block("ic10", jpeg2000), Block("is32", new byte[20]));
        Assert.Null(CustomDockIcons.Read(path));
        Assert.Equal("IconsIcnsNoPng", CustomDockIcons.Problem(path));
    }

    [Fact]
    public void BrokenLengthsAndForeignFilesAreRefused()
    {
        var good = Block("ic07", Png(128, Middle));
        byte[] whole = Block("icns", good);
        var broken = new[]
        {
            Icns(Block("ic07", Png(128, Middle), length: 0)),
            Icns(Block("ic07", Png(128, Middle), length: 7)),
            Icns(Block("ic07", Png(128, Middle), length: -1)),
            Icns(Block("ic07", Png(128, Middle), length: int.MaxValue)),
            Icns(good, Block("ic09", Png(16, Small), length: 100_000)), // a good picture first does not save the file
            Icns(good, [1, 2, 3]), // half a block header
            Save(whole[..^10]), // cut off
            Save(Block("icns", good, length: 4)),
            Save(Block("ICNS", good)),
            Save([]),
            Save([(byte)'i', (byte)'c', (byte)'n', (byte)'s']),
            Save(Png(128, Middle))
        };
        foreach (var path in broken)
        {
            Assert.Null(CustomDockIcons.Read(path));
            Assert.Equal("InvalidDockIcon", CustomDockIcons.Problem(path));
        }
    }

    [Fact]
    public void AFileOverTenMegabytesIsRefused()
    {
        var path = Icns(Block("ic07", Png(128, Middle)), Block("free", new byte[IcnsFile.MaxBytes]));
        Assert.Null(CustomDockIcons.Read(path));
        Assert.Equal("InvalidDockIcon", CustomDockIcons.Problem(path));
    }

    [Fact]
    public void TooManyBlocksAreRefused()
    {
        var path = Icns([.. Enumerable.Range(0, IcnsFile.MaxBlocks).Select(_ => Block("free", [])), Block("ic07", Png(128, Middle))]);
        Assert.Null(CustomDockIcons.Read(path));
    }

    [Fact]
    public void APictureThatWouldUnpackHugeIsSkipped()
    {
        // Only the size in the header counts: the decoder allocates by it.
        var huge = Png(16, Small);
        BinaryPrimitives.WriteInt32BigEndian(huge.AsSpan(16), 100_000);
        BinaryPrimitives.WriteInt32BigEndian(huge.AsSpan(20), 100_000);
        Assert.Null(CustomDockIcons.Read(Icns(Block("ic10", huge))));
        Assert.Equal(Middle, Pixel(CustomDockIcons.Read(Icns(Block("ic10", huge), Block("ic07", Png(128, Middle))), 384)!));
    }

    [Fact]
    public void ADamagedPictureGivesNoImageAndNoException()
    {
        var png = Png(128, Middle);
        foreach (var damaged in new[] { png[..30], png[..^20], [.. png[..33], .. new byte[100]] })
        {
            var path = Icns(Block("ic07", damaged));
            var thrown = Record.Exception(() => CustomDockIcons.Read(path));
            Assert.Null(thrown);
        }
    }

    [Theory]
    [InlineData(128)]
    [InlineData(384)]
    public void ADamagedPictureGivesWayToTheNextBestOne(int pixels)
    {
        byte[] Broken(int size) => [.. Png(size, Large)[..33], .. new byte[100]]; // sound up to its size, then nothing to decode
        foreach (var path in new[]
        {
            Icns(Block("ic07", Png(128, Middle)), Block("ic09", Broken(512))),
            Icns(Block("ic07", Broken(128)), Block("ic09", Png(512, Middle)))
        })
        {
            Assert.Null(CustomDockIcons.Problem(path));
            Assert.Equal(Middle, Pixel(CustomDockIcons.Read(path, pixels)!));
        }
    }

    [Fact]
    public void ASystemButtonTakesAnIcnsPictureToo() => Sta.Run(() =>
    {
        var picture = Assert.IsAssignableFrom<BitmapSource>(SystemIcons.Picture(SystemIcon.Apps, ThreeSizes(), 96));
        Assert.Equal(Middle, Pixel(picture));
    });
}
