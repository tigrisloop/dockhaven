using System.IO;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class MacIconPackTests
{
    [Fact]
    public void ThePackIsTheDefault() => Assert.True(new DockSettings().MacIconPack);

    [Theory]
    [InlineData(@"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", "brave")]
    [InlineData(@"C:\Windows\explorer.exe", "finder")]
    [InlineData(@"C:\Program Files\Microsoft Office\root\Office16\WINWORD.EXE", "word")]
    [InlineData(@"C:\Users\a\AppData\Local\WhatsApp\WhatsApp.Root.exe", "whatsapp")]
    [InlineData(@"C:\Windows\System32\notepad.exe", "notes")]
    public void KnownProgramsGetAPackPicture(string path, string key) => Assert.Equal(key, MacIconPack.KeyFor(path));

    [Theory]
    [InlineData(@"C:\Tools\unknownthing.exe")]
    [InlineData(@"C:\Tools\brave.lnk")]
    [InlineData(@"C:\Users\a\Downloads")]
    [InlineData("")]
    [InlineData(null)]
    public void OtherThingsKeepTheirOwnIcon(string? path) => Assert.Null(MacIconPack.KeyFor(path));

    [Fact]
    public void EveryPictureTheTablePointsAtIsInTheRepository()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        Assert.All(MacIconPack.Keys, key => Assert.True(File.Exists(Path.Combine(root!, "Assets", "IconPacks", "BigSur", key + ".png")), key));
    }
}

public class MacIconTileTests
{
    private static byte[] Image(int w, int h, byte cornerAlpha, byte centerAlpha)
    {
        var data = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                data[(y * w + x) * 4 + 3] = x > w / 4 && x < 3 * w / 4 && y > h / 4 && y < 3 * h / 4 ? centerAlpha : cornerAlpha;
        return data;
    }

    [Fact] public void ASolidSquareIconIsCutToTheTile() => Assert.True(MacIconPack.FillsTheSquare(Image(64, 64, 255, 255), 64, 64));
    [Fact] public void AShapeOnTransparencyGetsALightTile() => Assert.False(MacIconPack.FillsTheSquare(Image(64, 64, 0, 255), 64, 64));
    [Fact] public void TinyOrShortPicturesAreNotSquares()
    {
        Assert.False(MacIconPack.FillsTheSquare(new byte[16], 2, 2));
        Assert.False(MacIconPack.FillsTheSquare(new byte[10], 64, 64));
    }
}
