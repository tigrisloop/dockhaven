using System.Windows.Media;
using Dockhaven.Models;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class BrandIconSetTests
{
    [Fact]
    public void TheBundledSetLoadsAndEveryEntryIsWellFormed()
    {
        Assert.True(BrandIconSet.All.Count >= 30);
        Assert.Equal(BrandIconSet.All.Count, BrandIconSet.All.Select(i => i.Id).Distinct().Count());
        foreach (var icon in BrandIconSet.All)
        {
            Assert.Equal(6, icon.Hex.Length);
            Assert.All(icon.Exe, e => Assert.Equal(e.ToLowerInvariant(), e));
            Assert.All(icon.Hosts, h => Assert.Equal(h.ToLowerInvariant(), h));
            Assert.All(icon.App, a => Assert.Equal(a.ToLowerInvariant(), a));
            Assert.True(icon.Exe.Length + icon.App.Length + icon.Hosts.Length > 0, icon.Id);
            Assert.StartsWith("Simple Icons", BrandIconSet.Source);
        }
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=1", "youtube")]
    [InlineData("https://music.youtube.com/", "youtube")]
    [InlineData("https://web.whatsapp.com/", "whatsapp")]
    [InlineData("https://open.spotify.com/", "spotify")]
    [InlineData("https://twitter.com/x", "x")]
    [InlineData("C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe", "googlechrome")]
    [InlineData("C:\\Users\\a\\AppData\\Roaming\\Telegram Desktop\\Telegram.exe", "telegram")]
    [InlineData("shell:AppsFolder\\SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "spotify")]
    [InlineData("shell:AppsFolder\\5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", "whatsapp")]
    public void KnownAppsAndSitesAreMatched(string target, string id) => Assert.Equal(id, BrandIconSet.Match(target)?.Id);

    [Theory]
    [InlineData("https://notyoutube.com/")]            // a different site that merely ends in the same letters
    [InlineData("https://youtube.com.evil.example/")]
    [InlineData("C:\\Tools\\mychrome.exe")]
    [InlineData("C:\\Windows\\System32\\notepad.exe")]
    [InlineData("C:\\folder\\chrome.exe.txt")]
    [InlineData("")]
    [InlineData(null)]
    public void NothingElseIsMatched(string? target) => Assert.Null(BrandIconSet.Match(target));

    [Fact]
    public void OverlongTargetsAreIgnored() => Assert.Null(BrandIconSet.Match("https://youtube.com/" + new string('a', 3000)));

    [Fact]
    public void ModernIconsAreOffByDefault() => Assert.False(new DockSettings().ModernAppIcons);

    [Fact]
    public void EveryLogoDrawsOnAnSTAThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                foreach (var icon in BrandIconSet.All)
                {
                    var image = BrandIconSet.Draw(icon);
                    Assert.NotNull(image);
                    Assert.Equal(256, image!.PixelWidth);
                    // The glyph is really drawn: some pixel in the middle differs from the tile colour.
                    var pixels = new byte[4];
                    var all = new byte[256 * 256 * 4];
                    image.CopyPixels(all, 256 * 4, 0);
                    var centre = (128 * 256 + 128) * 4;
                    var corner = (2 * 256 + 2) * 4;
                    Assert.Equal(0, all[corner + 3]);                  // outside the rounded corner: transparent
                    Assert.Equal(255, all[centre + 3]);
                    Assert.Contains(all.Chunk(4).Select(p => (p[0], p[1], p[2])).Distinct().Count(), Enumerable.Range(3, 100000));
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    [Fact]
    public void LightBrandColoursGetADarkGlyph()
    {
        Assert.True(BrandIconSet.Light(Color.FromRgb(0xFF, 0xFC, 0x00)));    // Snapchat yellow
        Assert.False(BrandIconSet.Light(Color.FromRgb(0x42, 0x85, 0xF4)));
        Assert.False(BrandIconSet.Light(Color.FromRgb(0, 0, 0)));
    }
}
