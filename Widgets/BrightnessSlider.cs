using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Dockhaven.Widgets;

internal sealed class BrightnessSlider : Slider
{
    public BrightnessSlider()
    {
        Background = Brushes.Transparent;
        Focusable = true;
        SmallChange = 1;
        LargeChange = 10;
        SetResourceReference(StyleProperty, "WidgetSlider");
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var pressedTrack = GetTemplateChild("PART_Track") is Track { Thumb.IsMouseOver: false };
        base.OnPreviewMouseLeftButtonDown(e);
        // Move-to-point handles the initial click. Capture it so the same press can continue as a drag.
        if (pressedTrack && e.Handled)
        {
            Focus();
            CaptureMouse();
        }
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured || GetTemplateChild("PART_Track") is not Track track) return;
        var value = track.ValueFromPoint(e.GetPosition(track));
        if (double.IsFinite(value)) SetCurrentValue(ValueProperty, value);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        OnPreviewMouseMove(e);
        ReleaseMouseCapture();
        e.Handled = true;
    }
}
