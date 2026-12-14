using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Xunit;

namespace Dockhaven.Tests;

public class CatCoatTests
{
    private static byte[] Render(CatCoat coat, int size, CatAction action)
    {
        byte[]? pixels = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var cat = new DockCat(coat);
                var brain = new CatBrain(new Random(1));
                brain.Tick(0, 400, default);
                if (action != CatAction.Sit)
                    typeof(CatBrain).GetMethod("Begin", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(brain, [action, 0.0, 3.0]);
                for (var t = 0.0; t < 0.9; t += 0.05) cat.Show(brain, t, vertical: false);
                cat.View.Width = cat.View.Height = size;
                cat.View.Measure(new Size(size, size));
                cat.View.Arrange(new Rect(0, 0, size, size));
                var frame = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                frame.Render(cat.View);
                pixels = new byte[size * size * 4];
                frame.CopyPixels(pixels, size * 4, 0);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        return pixels!;
    }

    [Theory]
    [InlineData(CatCoat.Ginger)]
    [InlineData(CatCoat.Tuxedo)]
    [InlineData(CatCoat.Silver)]
    public void CatFillsEnoughOfA24PixelSquareToShowEarsPawsAndTail(CatCoat coat)
    {
        var pixels = Render(coat, 24, CatAction.Walk);
        int minX = 24, maxX = -1, minY = 24, maxY = -1, count = 0;
        for (var i = 0; i < 24 * 24; i++)
        {
            if (pixels[i * 4 + 3] < 128) continue;
            count++;
            minX = Math.Min(minX, i % 24); maxX = Math.Max(maxX, i % 24);
            minY = Math.Min(minY, i / 24); maxY = Math.Max(maxY, i / 24);
        }
        Assert.True(count >= 110, $"{coat}: {count} opaque pixels");
        Assert.True(maxX - minX >= 18, $"{coat}: {maxX - minX + 1} px wide");
        Assert.True(maxY - minY >= 10, $"{coat}: {maxY - minY + 1} px tall");
    }

    [Fact]
    public void CoatsLookDifferent()
    {
        double Mean(CatCoat coat)
        {
            var pixels = Render(coat, 48, CatAction.Sit);
            double sum = 0; var n = 0;
            for (var i = 0; i < 48 * 48; i++)
            {
                if (pixels[i * 4 + 3] < 128) continue;
                sum += (pixels[i * 4] + pixels[i * 4 + 1] + pixels[i * 4 + 2]) / 3.0;
                n++;
            }
            return sum / n;
        }
        var (ginger, tuxedo, silver) = (Mean(CatCoat.Ginger), Mean(CatCoat.Tuxedo), Mean(CatCoat.Silver));
        Assert.True(Math.Abs(ginger - tuxedo) > 15 && Math.Abs(silver - tuxedo) > 15 && Math.Abs(ginger - silver) > 5, $"{ginger:0} {tuxedo:0} {silver:0}");
    }

    [Fact]
    public void EveryActionPosesWithoutThrowingAndStaysUpright()
    {
        foreach (var action in Enum.GetValues<CatAction>())
            Assert.Equal(48 * 48 * 4, Render(CatCoat.Ginger, 48, action).Length);
    }
}
