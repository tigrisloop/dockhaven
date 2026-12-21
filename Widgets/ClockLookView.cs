using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// The dock clock drawn in one of the looks (flip, glass analog, neon, Arabic digits, progress ring, minimal, retro LCD). All vector, no
/// timer of its own: the clock tile calls <see cref="Apply"/> on its tick (once a second only when seconds are shown). The tree is
/// rebuilt only when the look or an option changes; a tick just sets text and angles.
/// </summary>
internal sealed class ClockLookView : Grid
{
    private ClockLooks.Options? _built;
    private Action<DateTime>? _update;
    private double _scale = 1;
    private bool _animate;

    internal ClockLookView()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        FlowDirection = FlowDirection.LeftToRight;
        IsHitTestVisible = false;
    }

    /// <summary>Draws <paramref name="now"/> in the look; <paramref name="animate"/> follows the Windows and Dockhaven animation settings.</summary>
    internal void Apply(ClockLooks.Options options, DateTime now, bool animate)
    {
        _animate = animate;
        if (_built != options)
        {
            _built = options;
            _scale = options.Size / 100d;
            Children.Clear();
            _update = options.Look switch
            {
                "flip" => BuildFlip(options),
                "glass" => BuildGlass(options),
                "neon" => BuildNeon(options),
                "arabic" => BuildArabic(options),
                "ring" => BuildRing(options),
                "minimal" => BuildMinimal(options),
                "lcd" => BuildLcd(options),
                _ => null
            };
        }
        _update?.Invoke(now);
    }

    // ---- Helpers -----------------------------------------------------------------------------

    private static SolidColorBrush Solid(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    /// <summary>The picked color, or <paramref name="fallback"/> when the choice is automatic and the look has its own default.</summary>
    private static Brush? Ink(ClockLooks.Options o, string? fallback = null) =>
        o.Color.Length > 0 ? Solid(o.Color) : fallback is null ? null : Solid(fallback);

    private static Color AccentColor() =>
        Application.Current?.TryFindResource("WidgetAccent") is SolidColorBrush accent ? accent.Color : Color.FromRgb(0x0A, 0x84, 0xFF);

    private TextBlock Text(ClockLooks.Options o, double size, FontWeight weight, Brush? ink, bool shadow = true)
    {
        var block = new TextBlock { FontSize = size * _scale, FontWeight = weight, VerticalAlignment = VerticalAlignment.Center };
        var family = ClockLooks.FontFamilyFor(o.Font, o.Look);
        if (family.Length > 0) block.FontFamily = new FontFamily(family);
        else block.SetResourceReference(TextBlock.FontFamilyProperty, "InterfaceFont");
        if (ink is not null) block.Foreground = ink;
        else block.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        if (o.Shadow && shadow) block.Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Opacity = 0.55, Color = Colors.Black };
        return block;
    }

    private static string Spoken(ClockLooks.Options o, DateTime now) =>
        ClockLooks.Spoken(now, o.Use12, CultureInfo.GetCultureInfo(UiText.Get("CultureName")));

    // ---- Flip --------------------------------------------------------------------------------

    /// <summary>One flip card: the digit folds shut and opens on the new one. Without animation the digit simply changes.</summary>
    private sealed class FlipCell
    {
        internal readonly Border Card;
        private readonly TextBlock _digit;
        private readonly ScaleTransform _fold = new(1, 1);
        private string _shown = "";

        internal FlipCell(TextBlock digit, Brush face, double width, double height)
        {
            _digit = digit;
            _digit.HorizontalAlignment = HorizontalAlignment.Center;
            _digit.RenderTransformOrigin = new Point(0.5, 0.5);
            _digit.RenderTransform = _fold;
            var inner = new Grid();
            inner.Children.Add(_digit);
            inner.Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center, Background = Solid("#88000000"), IsHitTestVisible = false });
            Card = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(4), Background = face, Margin = new Thickness(1), Child = inner };
        }

        internal void Set(string value, bool animate)
        {
            if (value == _shown) return;
            var first = _shown.Length == 0;
            _shown = value;
            if (!animate || first)
            {
                _digit.Text = value;
                return;
            }
            var close = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(70));
            close.Completed += (_, _) =>
            {
                _digit.Text = value;
                _fold.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(90)));
            };
            _fold.BeginAnimation(ScaleTransform.ScaleYProperty, close);
        }
    }

    private Action<DateTime> BuildFlip(ClockLooks.Options o)
    {
        var face = new LinearGradientBrush(Color.FromRgb(0x2A, 0x2D, 0x35), Color.FromRgb(0x17, 0x19, 0x1E), 90);
        var ink = Ink(o, "#FFFFFF");
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        FlipCell[] hour = [Cell(), Cell()], minute = [Cell(), Cell()], second = [Cell(), Cell()];
        var hourPanel = new StackPanel { Orientation = Orientation.Horizontal };
        var minutePanel = new StackPanel { Orientation = Orientation.Horizontal };
        var secondPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(3, 0, 0, 0), LayoutTransform = new ScaleTransform(0.62, 0.62) };
        foreach (var cell in hour) hourPanel.Children.Add(cell.Card);
        foreach (var cell in minute) minutePanel.Children.Add(cell.Card);
        foreach (var cell in second) secondPanel.Children.Add(cell.Card);
        var colon = Text(o, 12, FontWeights.Bold, null);
        colon.Text = ":";
        colon.Margin = new Thickness(1, 0, 1, 2);
        var suffix = Text(o, 8, FontWeights.SemiBold, null, shadow: false);
        suffix.VerticalAlignment = VerticalAlignment.Bottom;
        suffix.Margin = new Thickness(3, 0, 0, 4);
        row.Children.Add(hourPanel);
        row.Children.Add(colon);
        row.Children.Add(minutePanel);
        row.Children.Add(secondPanel);
        row.Children.Add(suffix);
        Children.Add(row);
        return now =>
        {
            var p = ClockLooks.Format(now, o.Use12, o.Seconds, TimeFormat.Arabic);
            var hours = o.Use12 && p.Hour.Length == 1 ? " " + p.Hour : p.Hour;   // a 12-hour single digit sits on the right card
            Set(hour, hours);
            Set(minute, p.Minute);
            Set(second, p.Seconds.Length == 0 ? "  " : p.Seconds);
            secondPanel.Visibility = o.Seconds ? Visibility.Visible : Visibility.Collapsed;
            hour[0].Card.Opacity = hours[0] == ' ' ? 0.28 : 1;
            suffix.Text = p.Suffix;
            suffix.Visibility = o.Use12 ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetName(this, Spoken(o, now));
        };

        FlipCell Cell() => new(Text(o, 19, FontWeights.Bold, ink, shadow: false), face, 17 * _scale, 30 * _scale);
        void Set(FlipCell[] cells, string value)
        {
            cells[0].Set(value.Length > 0 ? value[0].ToString() : " ", _animate);
            cells[1].Set(value.Length > 1 ? value[1].ToString() : " ", _animate);
        }
    }

    // ---- Glass analog ------------------------------------------------------------------------

    private Action<DateTime> BuildGlass(ClockLooks.Options o)
    {
        var size = 36 * _scale;
        var canvas = new Canvas { Width = size, Height = size };
        var disc = new Ellipse
        {
            Width = size, Height = size, StrokeThickness = 1,
            Fill = new LinearGradientBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF), 45),
            Stroke = new LinearGradientBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x25, 0xFF, 0xFF, 0xFF), 45)
        };
        if (o.Shadow) disc.Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1.5, Opacity = 0.4, Color = Colors.Black };
        canvas.Children.Add(disc);
        var center = size / 2;
        for (var i = 0; i < 12; i++)
        {
            var tick = new Line { X1 = center, Y1 = 2, X2 = center, Y2 = i % 3 == 0 ? 5.5 * _scale : 4 * _scale, StrokeThickness = i % 3 == 0 ? 1.4 : 0.8, Opacity = 0.75, RenderTransform = new RotateTransform(i * 30, center, center) };
            Stroke(tick, o, null);
            canvas.Children.Add(tick);
        }
        var hour = Hand(canvas, o, center, 0.5 * size / 2 + 1, 2.4, null);
        var minute = Hand(canvas, o, center, 0.78 * size / 2, 1.7, null);
        var second = Hand(canvas, o, center, 0.84 * size / 2, 0.9, "#FFFF453A");
        var hub = new Ellipse { Width = 3.6, Height = 3.6, Fill = Ink(o) ?? Brushes.White };
        Canvas.SetLeft(hub, center - 1.8);
        Canvas.SetTop(hub, center - 1.8);
        canvas.Children.Add(hub);
        Children.Add(canvas);
        return now =>
        {
            var (h, m, s) = ClockLooks.Hands(now, o.Seconds);
            ((RotateTransform)hour.RenderTransform).Angle = h;
            ((RotateTransform)minute.RenderTransform).Angle = m;
            ((RotateTransform)second.RenderTransform).Angle = s;
            second.Visibility = o.Seconds ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetName(this, Spoken(o, now));
        };
    }

    private static Line Hand(Canvas canvas, ClockLooks.Options o, double center, double length, double weight, string? fixedColor)
    {
        var hand = new Line { X1 = center, Y1 = center, X2 = center, Y2 = center - length, StrokeThickness = weight, StrokeEndLineCap = PenLineCap.Round, RenderTransform = new RotateTransform(0, center, center) };
        Stroke(hand, o, fixedColor);
        canvas.Children.Add(hand);
        return hand;
    }

    private static void Stroke(Shape shape, ClockLooks.Options o, string? fixedColor)
    {
        if (fixedColor is not null) shape.Stroke = Solid(fixedColor);
        else if (o.Color.Length > 0) shape.Stroke = Solid(o.Color);
        else shape.SetResourceReference(Shape.StrokeProperty, "TextPrimary");
    }

    // ---- Neon --------------------------------------------------------------------------------

    private Action<DateTime> BuildNeon(ClockLooks.Options o)
    {
        var color = o.Color.Length > 0 ? (Color)ColorConverter.ConvertFromString(o.Color) : AccentColor();
        var time = Text(o, 24, FontWeights.SemiBold, new SolidColorBrush(color), shadow: false);
        var small = Text(o, 9, FontWeights.SemiBold, new SolidColorBrush(color), shadow: false);
        small.VerticalAlignment = VerticalAlignment.Bottom;
        small.Margin = new Thickness(3, 0, 0, 6);
        // The glow is the style; "shadow off" leaves flat neon-colored digits.
        var glow = o.Shadow ? new DropShadowEffect { Color = color, BlurRadius = 11, ShadowDepth = 0, Opacity = 0.95 } : null;
        time.Effect = glow;
        small.Effect = glow;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(time);
        row.Children.Add(small);
        Children.Add(row);
        return now =>
        {
            var p = ClockLooks.Format(now, o.Use12, o.Seconds, TimeFormat.Arabic);
            time.Text = $"{p.Hour}:{p.Minute}";
            small.Text = (o.Seconds ? ":" + p.Seconds : "") + (o.Use12 ? " " + p.Suffix : "");
            row.Opacity = ClockLooks.NightDim(now);   // dimmer from 22:00 to 06:00
            System.Windows.Automation.AutomationProperties.SetName(this, Spoken(o, now));
        };
    }

    // ---- Arabic digits -----------------------------------------------------------------------

    private Action<DateTime> BuildArabic(ClockLooks.Options o)
    {
        var time = Text(o, 25, FontWeights.SemiBold, Ink(o));
        var small = Text(o, 10, FontWeights.SemiBold, Ink(o), shadow: false);
        small.VerticalAlignment = VerticalAlignment.Bottom;
        small.Margin = new Thickness(3, 0, 0, 7);
        small.Opacity = 0.8;
        var row = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight };
        row.Children.Add(time);
        row.Children.Add(small);
        Children.Add(row);
        return now =>
        {
            var p = ClockLooks.Format(now, o.Use12, o.Seconds, arabicDigits: true);   // Arabic-Indic digits in every interface language
            time.Text = $"{p.Hour}:{p.Minute}";
            // The marks keep the seconds and AM/PM in order even though the digits and the suffix are right-to-left text.
            small.Text = (o.Seconds ? "\u200E:" + p.Seconds : "") + (o.Use12 ? "\u200E " + p.Suffix : "");
            System.Windows.Automation.AutomationProperties.SetName(this, Spoken(o, now));
        };
    }

    // ---- Progress ring -----------------------------------------------------------------------

    private Action<DateTime> BuildRing(ClockLooks.Options o)
    {
        var size = 38 * _scale;
        const double thickness = 3;
        var radius = (size - thickness) / 2;
        var accent = o.Color.Length > 0 ? (Color)ColorConverter.ConvertFromString(o.Color) : AccentColor();
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Ellipse { Stroke = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), StrokeThickness = thickness });
        var arc = new Path { Stroke = new SolidColorBrush(accent), StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (o.Shadow) arc.Effect = new DropShadowEffect { Color = accent, BlurRadius = 6, ShadowDepth = 0, Opacity = 0.7 };
        grid.Children.Add(arc);
        var time = Text(o, 11, FontWeights.SemiBold, Ink(o), shadow: false);
        var suffix = Text(o, 6.5, FontWeights.SemiBold, Ink(o), shadow: false);
        suffix.Opacity = 0.75;
        suffix.Margin = new Thickness(0, -2, 0, 0);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        time.HorizontalAlignment = suffix.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(time);
        stack.Children.Add(suffix);
        grid.Children.Add(stack);
        Children.Add(grid);
        return now =>
        {
            var p = ClockLooks.Format(now, o.Use12, o.Seconds, TimeFormat.Arabic);
            time.Text = $"{p.Hour}:{p.Minute}";
            suffix.Text = p.Suffix;
            suffix.Visibility = o.Use12 ? Visibility.Visible : Visibility.Collapsed;
            var sweep = ClockLooks.RingFraction(now, o.Seconds) * 360;
            var end = Math.PI * (sweep - 90) / 180;
            var center = size / 2;
            arc.Data = new PathGeometry([new PathFigure(new Point(center, center - radius),
                [new ArcSegment(new Point(center + radius * Math.Cos(end), center + radius * Math.Sin(end)), new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise, true)], false)]);
            arc.Width = arc.Height = size;
            System.Windows.Automation.AutomationProperties.SetName(this, Spoken(o, now));
        };
    }

    // ---- Minimal -----------------------------------------------------------------------------

    private Action<DateTime> BuildMinimal(ClockLooks.Options o)
    {
        var hour = Text(o, 30, FontWeights.Light, Ink(o));
        var minute = Text(o, 13, FontWeights.SemiBold, Ink(o));
        var under = Text(o, 8.5, FontWeights.SemiBold, Ink(o), shadow: false);
        under.Opacity = 0.7;
        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        minute.VerticalAlignment = VerticalAlignment.Bottom;
        side.Children.Add(minute);
        side.Children.Add(under);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(hour);
        row.Children.Add(side);
        Children.Add(row);
        return now =>
        {
            var p = ClockLooks.Format(now, o.Use12, o.Seconds, TimeFormat.Arabic);
            hour.Text = p.Hour;
            minute.Text = p.Minute;
            under.Text = (o.Seconds ? p.Seconds : "") + (o.Use12 ? (o.Seconds ? " " : "") + p.Suffix : "");
            under.Visibility = under.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            System.Windows.Automation.AutomationProperties.SetName(this, Spoken(o, now));
        };
    }

    // ---- Retro LCD ---------------------------------------------------------------------------

    private Action<DateTime> BuildLcd(ClockLooks.Options o)
    {
        var ink = Ink(o, "#FF1E2418");
        var screen = new Border
        {
            CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2), Padding = new Thickness(7, 1, 7, 1),
            BorderBrush = Solid("#FF4A5244"),
            Background = new LinearGradientBrush(Color.FromRgb(0xCB, 0xD6, 0xBC), Color.FromRgb(0xAE, 0xBB, 0x9C), 90)
        };
        var ghost = Text(o, 24, FontWeights.Bold, Solid("#FF1E2418"), shadow: false);
        ghost.Opacity = 0.09;
        var time = Text(o, 24, FontWeights.Bold, ink, shadow: false);
        if (o.Shadow) time.Effect = new DropShadowEffect { Color = Color.FromArgb(0x70, 0x30, 0x38, 0x28), BlurRadius = 0, ShadowDepth = 1.6, Direction = 315, Opacity = 0.6 };
        var small = Text(o, 8.5, FontWeights.Bold, ink, shadow: false);
        small.VerticalAlignment = VerticalAlignment.Bottom;
        small.Margin = new Thickness(3, 0, 0, 6);
        var stack = new Grid();
        stack.Children.Add(ghost);
        stack.Children.Add(time);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(stack);
        row.Children.Add(small);
        screen.Child = row;
        Children.Add(screen);
        return now =>
        {
            var p = ClockLooks.Format(now, o.Use12, o.Seconds, TimeFormat.Arabic);
            ghost.Text = "88:88";
            time.Text = (p.Hour.Length == 1 ? " " : "") + $"{p.Hour}:{p.Minute}";
            small.Text = (o.Seconds ? p.Seconds : "") + (o.Use12 ? (o.Seconds ? "\n" : "") + p.Suffix : "");
            small.FontSize = (o.Seconds && o.Use12 ? 7 : 8.5) * _scale;
            System.Windows.Automation.AutomationProperties.SetName(this, Spoken(o, now));
        };
    }
}
