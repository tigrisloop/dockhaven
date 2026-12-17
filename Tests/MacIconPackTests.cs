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
