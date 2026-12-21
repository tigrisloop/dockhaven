using System.Windows;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven.Tests;

public class DockEffectsTests
{
    [Fact]
    public void EveryEffectHasAName()
    {
        Assert.Equal(19, EffectsLayer.Kinds.Length);
        Assert.Equal(EffectsLayer.Kinds.Length, EffectsLayer.Kinds.Distinct().Count());
        Assert.Contains("aurora", EffectsLayer.Kinds);
        Assert.Equal("off", EffectsLayer.SaveKinds(["unknown"]));
    }

    [Fact]
    public void EveryEffectRunsForAWhileWithoutGrowingOrBreaking() => Sta.Run(() =>
    {
        foreach (var kind in EffectsLayer.Kinds)
            foreach (var (width, height) in new[] { (900d, 70d), (70d, 900d), (240d, 60d) })
            {
                var effect = new DockParticleEffect { Width = width, Height = height };
                effect.Measure(new Size(width, height));
                effect.Arrange(new Rect(0, 0, width, height));
                effect.SetKind(kind);
                var most = 0;
                for (var step = 0; step < 400; step++) { effect.Step(); most = Math.Max(most, effect.Children.Count); }
                // Fireworks need a bar wider than 120 px to burst (DockEffects.Fireworks), so on a narrow side dock it draws nothing by design.
                if (!(kind == "fireworks" && width <= 120)) Assert.True(most > 0, $"{kind} at {width}x{height} never drew anything");
                Assert.True(effect.Children.Count < 600, $"{kind} at {width}x{height} drew {effect.Children.Count} things");
                foreach (UIElement child in effect.Children)
                {
                    Assert.True(child.Opacity is >= 0 and <= 1.0001, $"{kind}: opacity {child.Opacity}");
                }
                effect.SetKind("off");
                Assert.Empty(effect.Children);
            }
    });

    [Fact]
    public void TheOffEffectCostsNothing() => Sta.Run(() =>
    {
        var layer = new EffectsLayer();
        layer.SetKind("aurora", allowed: false);
        Assert.Empty(layer.Children);
        layer.SetKind("aurora", allowed: true);
        Assert.Single(layer.Children);
        layer.SetKind("off", allowed: true);
        Assert.Empty(layer.Children);
    });
}
