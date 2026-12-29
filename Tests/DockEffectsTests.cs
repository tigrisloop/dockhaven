using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class DockEffectsTests
{
    [Fact]
    public void ThereAreThirtyEffectsAndEachHasItsText()
    {
        Assert.Equal(30, EffectsLayer.Kinds.Length);
        Assert.Equal(EffectsLayer.Kinds.Length, EffectsLayer.Kinds.Distinct().Count());
        Assert.Equal("off", EffectsLayer.SaveKinds(["unknown"]));
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root!, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        // New texts wait in tools/pending-strings until the lead adds them to the English base.
        var files = new[] { Path.Combine(root!, "tools", "en_keys.json"), Path.Combine(root!, "tools", "pending-strings", "effects.json") };
        var keys = files.Where(File.Exists).SelectMany(file => JsonDocument.Parse(File.ReadAllText(file)).RootElement.EnumerateObject().Select(text => text.Name)).ToHashSet();
        Assert.All(EffectsLayer.Kinds, kind => Assert.Contains("DockEffect" + char.ToUpperInvariant(kind[0]) + kind[1..], keys));
    }

    private static DockParticleEffect Make(string kind, double width, double height, bool alwaysDark = false)
    {
        var effect = new DockParticleEffect(kind, alwaysDark) { Width = width, Height = height };
        effect.Measure(new Size(width, height));
        effect.Arrange(new Rect(0, 0, width, height));
        return effect;
    }

    [Fact]
    public void EveryEffectDrawsOnEveryDockShapeWithoutGrowing() => Sta.Run(() =>
    {
        foreach (var kind in EffectsLayer.Kinds)
            foreach (var (width, height) in new[] { (900d, 70d), (70d, 900d), (240d, 60d), (44d, 300d) })
            {
                var effect = Make(kind, width, height);
                int drawn = 0, most = 0;
                for (var step = 0; step < 300; step++)
                {
                    effect.Step();
                    most = Math.Max(most, effect.Things);
                    if (step % 25 != 24) continue;
                    var picture = effect.Raster;
                    if (picture.Pixels.Any(pixel => pixel >> 24 > 20)) drawn++;
                    // A colour stronger than its opacity is not a valid premultiplied pixel and would show as a bright dot.
                    Assert.DoesNotContain(picture.Pixels, pixel => (pixel >> 16 & 255) > pixel >> 24 || (pixel >> 8 & 255) > pixel >> 24 || (pixel & 255) > pixel >> 24);
                    Assert.Equal(0u, picture.Pixels[0]);           // the dock's round corner stays clear
                }
                Assert.True(drawn >= 6, $"{kind} at {width}x{height} showed something in only {drawn} of 12 looks");
                Assert.True(most < 1200, $"{kind} at {width}x{height} had {most} things");
            }
    });

    [Fact]
    public void AFrameMakesNoGarbage() => Sta.Run(() =>
    {
        foreach (var kind in EffectsLayer.Kinds)
        {
            var effect = Make(kind, 900, 70);
            for (var step = 0; step < 80; step++) effect.Step();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var step = 0; step < 100; step++) effect.Step();
            var each = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;
            Assert.True(each < 1000, $"{kind} allocates {each} bytes in each frame");
        }
    });

    [Fact]
    public void AMagnifyingDockOnlyStretchesThePictureAndAChangedDockStartsAnew() => Sta.Run(() =>
    {
        foreach (var kind in EffectsLayer.Kinds)
        {
            // Always dark: a change between light and dark starts anew too, and tests on other threads switch the theme.
            var effect = Make(kind, 900, 70, alwaysDark: true);
            effect.Step();
            var first = effect.Raster.Pixels;
            foreach (var width in new[] { 930d, 985, 1200, 900 })  // one frame each: the pointer passes over the icons
            {
                Resize(width);
                effect.Step();
                Assert.Same(first, effect.Raster.Pixels);
            }
            foreach (var width in new[] { 300d, 1400 })
            {
                Resize(width);
                for (var step = 0; step < 30; step++) effect.Step();
                Assert.Equal((int)Math.Ceiling(width * effect.Raster.Scale), effect.Raster.Width);
                Assert.Equal(effect.Raster.Width, effect.Picture!.PixelWidth);
            }

            void Resize(double width)
            {
                effect.Width = width;
                effect.Measure(new Size(width, 70));
                effect.Arrange(new Rect(0, 0, width, 70));
            }
        }
    });

    [Fact]
    public void ASizeTooSmallForAnEffectNeverThrows() => Sta.Run(() =>
    {
        foreach (var kind in EffectsLayer.Kinds)
            foreach (var (width, height) in new[] { (20d, 10d), (20d, 16d), (300d, 11d), (300d, 16d) })
            {
                var effect = Make(kind, width, height);
                for (var step = 0; step < 40; step++) effect.Step();
            }
    });

    [Fact]
    public void ADockThatChangesItsLengthUnderThePointerKeepsItsEffect()
    {
        Assert.True(DockParticleEffect.SameDock(1.05, 1, pointerOn: false));
        Assert.False(DockParticleEffect.SameDock(1.4, 1, pointerOn: false));
        Assert.True(DockParticleEffect.SameDock(1.4, 1, pointerOn: true));     // magnifying, bottom or top dock
        Assert.True(DockParticleEffect.SameDock(1, 1.4, pointerOn: true));     // magnifying, side dock
        Assert.False(DockParticleEffect.SameDock(12, 0.08, pointerOn: true));  // moved to another edge
    }

    [Fact]
    public void ALongRunStartsAgainBeforeTimeStopsCounting() => Sta.Run(() =>
    {
        var effect = Make("planes", 100, 30);
        var most = 0f;
        for (var step = 0; step < DockParticleEffect.LongRun / 3 + 100; step++) { effect.Step(1000); most = Math.Max(most, effect.Time); }
        Assert.True(most <= DockParticleEffect.LongRun);
        Assert.True(effect.Time < 1000);
    });

    [Fact]
    public void TheOffEffectCostsNothing() => Sta.Run(() =>
    {
        var layer = new EffectsLayer();
        layer.SetKind("aurora", allowed: false);
        Assert.Empty(layer.Children);
        layer.SetKind("aurora", allowed: true);
        Assert.Single(layer.Children);
        layer.SetKind("koi", allowed: true);
        Assert.Single(layer.Children);
        layer.SetKind("off", allowed: true);
        Assert.Empty(layer.Children);
    });
}
