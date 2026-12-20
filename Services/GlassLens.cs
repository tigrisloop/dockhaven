using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Dockhaven.Services;

/// <summary>Glass style "Lens" settings, each 0..100. Off by default ("Classic" glass stays).</summary>
public sealed record LensSettings(bool Enabled = false, int Refraction = 60, int Aberration = 35, int Highlight = 60, int Blur = 40)
{
    public LensSettings Clean() => this with { Refraction = Math.Clamp(Refraction, 0, 100), Aberration = Math.Clamp(Aberration, 0, 100), Highlight = Math.Clamp(Highlight, 0, 100), Blur = Math.Clamp(Blur, 0, 100) };
}

/// <summary>The rules around the lens: when it may run, and how dark the veil must be so that white icons and text keep a 4.5:1 contrast over any picture.</summary>
public static class LensMath
{
    /// <summary>Veil colour (the dock's usual dark blue-black).</summary>
    public static readonly Color VeilColor = Color.FromRgb(12, 12, 19);

    /// <summary>The weakest veil that keeps white text at WCAG AA (4.5:1) even over pure white behind the dock.</summary>
    public const double MinVeil = 0.62;

    public static double VeilAlpha(bool maximizedBehind) => maximizedBehind ? 0.80 : MinVeil;

    /// <summary>Contrast of white over a background made of <paramref name="behind"/> (0..1 sRGB grey) under the veil.</summary>
    public static double WhiteContrast(double behind, double veilAlpha)
    {
        var v = VeilColor; var c = (v.R + v.G + v.B) / 3.0 / 255;
        var shown = behind * (1 - veilAlpha) + c * veilAlpha;
        return 1.05 / (Linear(shown) + 0.05);
    }

    private static double Linear(double s) => s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);

    /// <summary>Why the lens must not run now (a UiText key), or null when it may.</summary>
    public static string? WhyNot(bool highContrast, bool powerSaver, bool solidQuality, bool captureWorks) =>
        highContrast ? "LensNotHighContrast" : powerSaver ? "LensNotPowerSaver" : solidQuality ? "LensNotSolid" : !captureWorks ? "LensNoCapture" : null;

    public static double RefractionPixels(int percent, double heightPixels) => percent / 100.0 * Math.Min(heightPixels * 0.5, 40);
    public static double AberrationPixels(int percent) => percent / 100.0 * 4;
    public static double BlurRadius(int percent) => percent / 100.0 * 10;
    public static double BandPixels(double heightPixels) => Math.Max(6, Math.Min(heightPixels * 0.45, 28));
}

/// <summary>The lens as a WPF pixel shader (Assets/Shaders/Lens.hlsl compiled by tools/compile_shader.ps1, embedded as lens.ps).</summary>
internal sealed class LensEffect : ShaderEffect
{
    private static readonly PixelShader Shader = Load();
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(LensEffect), 0);
    public static readonly DependencyProperty Geometry = DependencyProperty.Register(nameof(Geometry), typeof(Point4D), typeof(LensEffect), new UIPropertyMetadata(default(Point4D), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty Optics = DependencyProperty.Register(nameof(Optics), typeof(Point4D), typeof(LensEffect), new UIPropertyMetadata(default(Point4D), PixelShaderConstantCallback(1)));
    public static readonly DependencyProperty Veil = DependencyProperty.Register(nameof(Veil), typeof(Point4D), typeof(LensEffect), new UIPropertyMetadata(default(Point4D), PixelShaderConstantCallback(2)));

    public LensEffect() { PixelShader = Shader; UpdateShaderValue(InputProperty); UpdateShaderValue(Geometry); UpdateShaderValue(Optics); UpdateShaderValue(Veil); }
    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public Point4D GeometrySet { get => (Point4D)GetValue(Geometry); set => SetValue(Geometry, value); }
    public Point4D OpticsSet { get => (Point4D)GetValue(Optics); set => SetValue(Optics, value); }
    public Point4D VeilSet { get => (Point4D)GetValue(Veil); set => SetValue(Veil, value); }

    private static PixelShader Load()
    {
        var shader = new PixelShader();
        using var stream = typeof(LensEffect).Assembly.GetManifestResourceStream("lens.ps") ?? throw new InvalidOperationException("The lens shader is missing.");
        shader.SetStreamSource(stream);
        shader.Freeze();
        return shader;
    }
}

/// <summary>Draws the lens glass for a dock-sized piece of screen.</summary>
internal static class GlassLens
{
    /// <summary>The finished glass picture for <paramref name="sharp"/> (the screen behind the dock, device pixels, taken without the dock), or null if it could not be drawn.</summary>
    public static BitmapSource? Render(BitmapSource sharp, LensSettings settings, double cornerPixels, bool maximizedBehind)
    {
        try
        {
            var s = settings.Clean();
            int w = sharp.PixelWidth, h = sharp.PixelHeight;
            var depth = Math.Min(w, h);
            if (w < 8 || h < 8) return null;
            var image = new Image { Source = sharp, Width = w, Height = h, Stretch = Stretch.Fill };
            if (s.Blur > 0) image.Effect = new BlurEffect { Radius = LensMath.BlurRadius(s.Blur), KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
            var holder = new Border { Width = w, Height = h, Child = image, ClipToBounds = true };
            var veil = LensMath.VeilColor;
            holder.Effect = new LensEffect
            {
                GeometrySet = new Point4D(w, h, Math.Min(cornerPixels, depth / 2.0), LensMath.BandPixels(depth)),
                OpticsSet = new Point4D(LensMath.RefractionPixels(s.Refraction, h), LensMath.AberrationPixels(s.Aberration), s.Highlight / 100.0, LensMath.VeilAlpha(maximizedBehind)),
                VeilSet = new Point4D(veil.R / 255.0, veil.G / 255.0, veil.B / 255.0, 0),
            };
            holder.Measure(new Size(w, h)); holder.Arrange(new Rect(0, 0, w, h)); holder.UpdateLayout();
            var target = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            target.Render(holder);
            target.Freeze();
            return target;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException or OutOfMemoryException) { return null; }
    }
}
