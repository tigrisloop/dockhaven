using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Windows.Devices.Sensors;

namespace Dockhaven.Widgets;

/// <summary>
/// A small compass: a green arrow points at the Qibla with the Kaaba on its tip. Without a compass sensor the arrow shows the
/// bearing from north (up = north). With one (tablets, 2-in-1 laptops) it also turns with the device, so it points the right way live.
/// </summary>
internal sealed class QiblaCompass : Canvas
{
    private const double Size = 84, Centre = Size / 2, Radius = 30;
    private readonly RotateTransform _arrowTurn = new();
    private readonly TextBlock _kaaba = new() { Text = "\U0001F54B", FontSize = 20, FlowDirection = FlowDirection.LeftToRight };
    private readonly TextBlock _north = new() { Text = "N", FontSize = 9, FontWeight = FontWeights.Bold, Opacity = .65, FlowDirection = FlowDirection.LeftToRight };
    private Compass? _compass;
    private double _bearing, _heading;

    internal bool HasHeading { get; private set; }
    internal event Action? HeadingStatusChanged;

    internal QiblaCompass(double bearing)
    {
        Width = Height = Size;
        FlowDirection = FlowDirection.LeftToRight;
        var ring = new Ellipse { Width = Radius * 2 + 12, Height = Radius * 2 + 12, Stroke = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), StrokeThickness = 1.2 };
        SetLeft(ring, Centre - ring.Width / 2);
        SetTop(ring, Centre - ring.Height / 2);
        Children.Add(ring);
        var arrow = new Polygon
        {
            Points = [new(Centre, Centre - Radius + 8), new(Centre + 6, Centre + 2), new(Centre, Centre - 3), new(Centre - 6, Centre + 2)],
            Fill = new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)),
            RenderTransformOrigin = new Point(Centre / Size, Centre / Size),
            RenderTransform = _arrowTurn
        };
        arrow.Width = Size; arrow.Height = Size; // the polygon is drawn in the canvas' own coordinates; rotate around its centre
        Children.Add(arrow);
        Children.Add(_north);
        Children.Add(_kaaba);
        SetBearing(bearing);
        Place();
    }

    internal void SetBearing(double bearing)
    {
        _bearing = bearing;
        Place();
    }

    /// <summary>Where the arrow points on screen: the Qibla bearing minus the way the device faces.</summary>
    internal static double Angle(double bearing, double heading) => ((bearing - heading) % 360 + 360) % 360;

    private void Place()
    {
        var angle = Angle(_bearing, _heading);
        _arrowTurn.Angle = angle;
        var radians = angle * Math.PI / 180;
        var tip = Radius + 2;
        // The Kaaba stays upright at the arrow's tip.
        SetLeft(_kaaba, Centre + Math.Sin(radians) * tip - 13);
        SetTop(_kaaba, Centre - Math.Cos(radians) * tip - 15);
        var north = -_heading * Math.PI / 180; // where north is on screen
        SetLeft(_north, Centre + Math.Sin(north) * (Radius + 14) - 3.5);
        SetTop(_north, Centre - Math.Cos(north) * (Radius + 14) - 7);
    }

    /// <summary>Starts listening to the compass sensor, if this PC has one.</summary>
    internal void Start()
    {
        try
        {
            _compass = Compass.GetDefault();
            if (_compass is null) return;
            _compass.ReportInterval = Math.Max(_compass.MinimumReportInterval, 100);
            _compass.ReadingChanged += Reading;
            UpdateHeading(_compass.GetCurrentReading());
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            Services.AppLog.Write("Compass unavailable: " + ex.Message);
            Stop();
        }
    }

    internal void Stop()
    {
        if (_compass is null) return;
        try { _compass.ReadingChanged -= Reading; _compass.ReportInterval = 0; }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
        _compass = null;
        UpdateHeading(null);
    }

    private void Reading(Compass sender, CompassReadingChangedEventArgs args)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(sender, _compass)) UpdateHeading(args.Reading);
        });
    }

    private void UpdateHeading(CompassReading? reading)
    {
        // Windows supplies the compass heading through sensor fusion. Qibla bearings use geographic north.
        var heading = reading?.HeadingAccuracy is MagnetometerAccuracy.Approximate or MagnetometerAccuracy.High
            ? reading.HeadingTrueNorth : null;
        _heading = heading ?? 0;
        Place();
        if (HasHeading == heading.HasValue) return;
        HasHeading = heading.HasValue;
        HeadingStatusChanged?.Invoke();
    }
}
