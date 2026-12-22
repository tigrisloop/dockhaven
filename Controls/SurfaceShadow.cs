using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Dockhaven;

/// <summary>
/// The soft shadow around a rounded surface, as the surface's own first child. An effect on the surface itself is drawn again,
/// blur included and over its whole width, whenever anything inside it changes (a clock digit, a ring): with a clock that flips every
/// second that was most of the dock's idle cost. This one is drawn once, kept as a picture, and drawn again only when the size changes.
/// Only the part outside the surface is painted, so a see-through surface stays as clear as it is.
/// </summary>
internal sealed class SurfaceShadow : Decorator
{
    private readonly Border _body = new();
    private readonly Border _ring;

    public SurfaceShadow()
    {
        IsHitTestVisible = false;
        // The surface's own background casts the shadow, so a see-through dock keeps its lighter one. (Level 1 is the ring.)
        _body.SetBinding(Border.BackgroundProperty, new Binding(nameof(Border.Background)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Border), 2) });
        _ring = new Border { Child = _body };
        Child = _ring;
        Loaded += (_, _) => Cache(VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    public CornerRadius CornerRadius { get => _body.CornerRadius; set => _body.CornerRadius = value; }
    public double Blur { get; set; } = 20;
    public double Strength { get; set; } = 0.38;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Cache(newDpi.DpiScaleX);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        _body.Effect ??= new DropShadowEffect { Color = Colors.Black, BlurRadius = Blur, ShadowDepth = 3, Direction = 270, Opacity = Strength, RenderingBias = RenderingBias.Performance };
        var size = info.NewSize;
        var room = 2 * Blur;
        var ring = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(-room, -room, size.Width + 2 * room, size.Height + 2 * room)),
            new RectangleGeometry(new Rect(size), CornerRadius.TopLeft, CornerRadius.TopLeft));
        ring.Freeze();
        _ring.Clip = ring;
    }

    private void Cache(double scale)
    {
        var cache = new BitmapCache(scale);
        cache.Freeze();
        CacheMode = cache;
    }
}
