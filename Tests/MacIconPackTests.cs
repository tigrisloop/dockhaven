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

    [Theory]
    [InlineData("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", "calculator")]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", "notes")]
    [InlineData("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "terminal")]
    [InlineData("Microsoft.ScreenSketch_8wekyb3d8bbwe!App", "snippingtool")]
    [InlineData(@"shell:AppsFolder\Microsoft.Windows.Explorer", "finder")]
    [InlineData("MSEdge", "edge")]
    [InlineData("Claude_pzs8sxrjxfjjc!Claude", "claude")]
    [InlineData("md.obsidian", "obsidian")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "spotify")]
    public void StoreAppsGetAPackPicture(string appId, string key) => Assert.Equal(key, MacIconPack.KeyFor(appId));

    [Fact]
    public void GoldenGateProgramsHaveRenditionsInSeveralSizes()
    {
        Assert.Equal([32, 48, 64, 128], MacIconPack.SizesFor("finder"));
        Assert.Equal([32, 48, 64, 128, 256], MacIconPack.SizesFor("brave"));
        Assert.Equal([32, 48, 64, 128, 256], MacIconPack.SizesFor("vscode"));
    }

    [Theory]
    [InlineData(@"C:\Apps\vim.exe", "vim")]
    [InlineData(@"C:\Apps\brave-bin.exe", "brave-bin")]
    [InlineData("org.DolphinEmu.dolphin-emu", "org.DolphinEmu.dolphin-emu")]
    public void TheFullThemeAddsProgramsWithoutAHandWrittenWindowsMapping(string target, string key) =>
        Assert.Equal(key, MacIconPack.KeyFor(target));

    [Fact]
    public void EveryPictureTheTablePointsAtIsInTheRepository()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        Assert.Contains(MacIconPack.Keys, key => MacIconPack.HasGoldenGate(key));
        Assert.Contains(MacIconPack.Keys, key => !MacIconPack.HasGoldenGate(key));
        foreach (var key in MacIconPack.Keys)
        {
            if (MacIconPack.HasGoldenGate(key))
                foreach (var size in MacIconPack.SizesFor(key))
                    Assert.True(File.Exists(Path.Combine(root!, "Assets", "IconPacks", "GoldenGate", $"{key}-{size}.png")), $"{key}-{size}");
            else
                Assert.True(File.Exists(Path.Combine(root!, "Assets", "IconPacks", "BigSur", key + ".png")), key);
        }
        Assert.True(File.Exists(Path.Combine(root!, "Assets", "IconPacks", "GoldenGate", "brave-256.png")));
        Assert.False(File.Exists(Path.Combine(root!, "Assets", "IconPacks", "GoldenGate", "finder-256.png")));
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

public class MacIconMaskTests
{
    [Theory]
    [InlineData(@"C:\Tools\thing.exe", true)]
    [InlineData(@"shell:AppsFolder\Vendor.App_abc!App", true)]
    [InlineData("Vendor.App_8wekyb3d8bbwe!App", true)]
    [InlineData(@"C:\Users\a\Downloads", false)]
    [InlineData(@"C:\Users\a\report.docx", false)]
    [InlineData("https://example.com", false)]
    [InlineData("ms-settings:sound", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyProgramsGetThePackMask(string? target, bool expected) => Assert.Equal(expected, MacIconPack.IsProgram(target));

    [Fact]
    public void ProgramsThePackCoversAreNeverMasked() => Sta.Run(() =>
    {
        var own = System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, Enumerable.Repeat((byte)255, 64 * 64 * 4).ToArray(), 64 * 4);
        Assert.Same(own, MacIconPack.Masked(@"C:\Windows\explorer.exe", own)); // in the pack
        Assert.Same(own, MacIconPack.Masked(@"C:\Users\a\Downloads", own));    // not a program
        Assert.NotSame(own, MacIconPack.Masked(@"C:\Tools\unknownthing.exe", own));
    });
}
