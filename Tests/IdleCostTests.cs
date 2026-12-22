using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class IdleCostTests
{
    [Theory]
    [InlineData(2, 16, 8, false)]
    [InlineData(1, 16, 8, true)]   // an old graphics card
    [InlineData(0, 16, 8, true)]   // drawn by the processor
    [InlineData(2, 4, 8, true)]
    [InlineData(2, 16, 2, true)]
    public void A_weak_pc_is_told_by_its_graphics_memory_or_cores(int tier, long gigabytes, int cores, bool weak) =>
        Assert.Equal(weak, WeakPc.IsWeak(tier, gigabytes << 30, cores));

    [Fact]
    public void One_wrong_card_does_not_close_the_dock_but_a_repeating_error_does()
    {
        var errors = new App.CardErrors();
        var wrongCard = new InvalidOperationException("Specified element is already the logical child of another element.");
        Assert.False(errors.Allow(wrongCard, 0)); // still starting: there may be no dock to keep
        errors.Started = true;
        Assert.True(errors.Allow(wrongCard, 0));
        Assert.True(errors.Allow(wrongCard, 1_000));
        Assert.False(errors.Allow(wrongCard, 2_000));
        Assert.True(errors.Allow(wrongCard, 70_000));
        Assert.False(errors.Allow(new ObjectDisposedException("x"), 200_000));
        Assert.False(errors.Allow(new NullReferenceException(), 200_000));
    }

    [Fact]
    public void Glass_counts_only_windows_that_reach_under_the_dock()
    {
        var dock = new Int32Rect(0, 1294, 3440, 104);
        Assert.False(ScreenGlass.Meet(new Int32Rect(0, 0, 3440, 1294), dock)); // a maximized window ends where the dock begins
        Assert.True(ScreenGlass.Meet(new Int32Rect(500, 900, 800, 400), dock));
        Assert.False(ScreenGlass.Meet(new Int32Rect(-1000, 1200, 1000, 200), dock)); // the next screen
        // The frame a maximized window claims past the work area is cut off before it is compared with the dock.
        Assert.False(ScreenGlass.Meet(ScreenGlass.Common(new Int32Rect(-13, -13, 3466, 1320), new Int32Rect(0, 0, 3440, 1294)), dock));
        Assert.Equal(Int32Rect.Empty, ScreenGlass.Common(new Int32Rect(0, 0, 10, 10), new Int32Rect(10, 0, 10, 10)));
        Assert.Equal((null, 0), ScreenGlass.Copy([], dock, 0));
    }

    /// <summary>The shadow that is drawn once looks like the effect it replaces. Inside a see-through surface the old one also darkened the surface; the new one leaves it clear.</summary>
    [Theory]
    [InlineData(255)]
    [InlineData(172)] // the grey frost
    [InlineData(69)]  // a dock the user made see-through
    public void The_cached_shadow_looks_like_the_effect_it_replaces(byte alpha) => Sta.Run(() =>
    {
        Border Surface() => new() { Width = 300, Height = 60, CornerRadius = new CornerRadius(18), Background = new SolidColorBrush(Color.FromArgb(alpha, 70, 130, 180)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var old = Surface();
        old.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 3, Direction = 270, Opacity = 0.38, RenderingBias = RenderingBias.Performance };
        var now = Surface();
        now.Child = new SurfaceShadow { CornerRadius = new CornerRadius(18) };
        var (before, after) = (Pixels(old, "shadow-old.png"), Pixels(now, "shadow-new.png"));
        var worst = 0;
        for (var i = 0; i < before.Length; i++)
        {
            int x = i / 4 % 380, y = i / 4 / 380;
            if (alpha < 255 && x is >= 40 and < 340 && y is >= 40 and < 100) after[i] = before[i];
            worst = Math.Max(worst, Math.Abs(before[i] - after[i]));
        }
        Assert.True(worst <= 40, $"the shadow differs by {worst}"); // a few soft pixels on the round corners themselves
        Assert.Contains(after.Where((_, i) => i / 4 / 380 is > 100 and < 106), value => value < 250); // there is a shadow at all
        var different = before.Zip(after).Count(p => Math.Abs(p.First - p.Second) > 6);
        Assert.True(different < before.Length / 500, $"{different} of {before.Length} values differ");

        static byte[] Pixels(FrameworkElement surface, string name)
        {
            var page = new Grid { Width = 380, Height = 140, Background = Brushes.White };
            page.Children.Add(surface);
            page.Measure(new Size(380, 140));
            page.Arrange(new Rect(0, 0, 380, 140));
            page.UpdateLayout();
            var picture = new RenderTargetBitmap(380, 140, 96, 96, PixelFormats.Pbgra32);
            picture.Render(page);
            if (Environment.GetEnvironmentVariable("DOCKHAVEN_SHOTS") is { Length: > 0 } folder)
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(picture));
                using var file = File.Create(Path.Combine(folder, name));
                png.Save(file);
            }
            var pixels = new byte[380 * 140 * 4];
            picture.CopyPixels(pixels, 380 * 4, 0);
            return pixels;
        }
    });
}
