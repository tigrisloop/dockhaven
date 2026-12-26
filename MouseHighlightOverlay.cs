using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// A ring that shows where a click landed and fades: click-through, never focused, and seen by screen recorders. One
/// window, made at the first ring and moved for every next one; hidden in between, when nothing runs. It knows nothing
/// of who asks for a ring. Used from the thread that made it.
/// </summary>
internal sealed class MouseHighlightOverlay(Action<nint>? created = null) : IDisposable
{
    internal const double Across = 48;
    private Window? _window;

    internal static FrameworkElement Picture(Color colour) => new Ellipse
    {
        Width = Across, Height = Across, StrokeThickness = 3,
        Stroke = new SolidColorBrush(colour), Fill = new SolidColorBrush(colour) { Opacity = 0.4 }
    };

    /// <summary>A ring of this colour around the point, given in screen pixels.</summary>
    internal void Show(int x, int y, Color colour)
    {
        var window = _window ??= Create();
        var ring = Picture(colour);
        window.Content = ring;
        var size = (int)Math.Round(Across * Displays.DpiAt(x, y) / 96);
        var area = new Int32Rect(x - size / 2, y - size / 2, size, size);
        var handle = Displays.Handle(window);
        Displays.Move(handle, area);
        window.Show();
        Displays.Move(handle, area); // Show, or a display with another scale, may have moved or sized it
        SetWindowPos(handle, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0213 /* NOSIZE NOMOVE NOACTIVATE NOOWNERZORDER */);

        var time = TimeSpan.FromMilliseconds(450);
        if (AnimationPolicy.Allowed) // the ring itself stays without it, only the movement goes
        {
            var scale = new ScaleTransform();
            (ring.RenderTransform, ring.RenderTransformOrigin) = (scale, new Point(0.5, 0.5));
            var grow = new DoubleAnimation(0.5, 1, time);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        }
        var fade = new DoubleAnimation(1, 0, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) => { if (window.Content == ring) window.Hide(); }; // not when a newer ring has taken its place
        ring.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private Window Create()
    {
        var window = new Window
        {
            Title = "Dockhaven Click Ring", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true,
            Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, IsHitTestVisible = false,
            Focusable = false, WindowStartupLocation = WindowStartupLocation.Manual, Width = Across, Height = Across
        };
        window.Closed += (_, _) => { if (_window == window) _window = null; };
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */);
        created?.Invoke(handle);
        return window;
    }

    public void Dispose() => _window?.Close();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
