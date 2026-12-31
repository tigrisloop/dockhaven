using System.Windows;
using System.Windows.Media;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// One small bar per band, growing from the middle; in silence they are a flat line. The shapes are drawn once and only resized, so a
/// new frame needs no layout and no new drawing. Decoration only: no click and nothing for Narrator.
/// </summary>
internal sealed class VisualizerBars : FrameworkElement
{
    internal const double Flat = 2, Tallest = 14;
    private const double BarWidth = 3, Gap = 2;

    private readonly RectangleGeometry[] _bars = new RectangleGeometry[LoopbackLevels.Bands];

    public VisualizerBars()
    {
        Width = _bars.Length * (BarWidth + Gap) - Gap;
        Height = Tallest;
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Center;
        FlowDirection = FlowDirection.LeftToRight; // low notes on the left in every language
        for (var i = 0; i < _bars.Length; i++) _bars[i] = new RectangleGeometry(Bar(i, 0), 1, 1);
    }

    internal static double BarHeight(float level) => Flat + (float.IsFinite(level) ? Math.Clamp(level, 0, 1) : 0) * (Tallest - Flat);

    private static Rect Bar(int index, float level)
    {
        var height = BarHeight(level);
        return new Rect(index * (BarWidth + Gap), (Tallest - height) / 2, BarWidth, height);
    }

    internal void Show(float[] levels)
    {
        for (var i = 0; i < _bars.Length && i < levels.Length; i++) _bars[i].Rect = Bar(i, levels[i]);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        foreach (var bar in _bars) drawing.DrawGeometry(Brushes.White, null, bar);
    }
}
