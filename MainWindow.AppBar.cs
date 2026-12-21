using System.Windows;
using System.Windows.Media;
using Dockhaven.Models;
using Dockhaven.Services;
using ScreenEdge = Dockhaven.Edge;

namespace Dockhaven;

public partial class MainWindow
{
    // The full dock holds back its own strip, like the compact docks do: a maximized window stops at the dock instead of running under it.
    // (In Windows-taskbar replacement mode the session does this itself; with auto-hide on nothing is reserved.)
    private AppBarReservation? _dockStrip;

    /// <summary>The strip the full dock holds back on the main display (screen pixels), or null while it reserves nothing.</summary>
    internal Int32Rect? ReservedStrip => _dockStrip?.Reserved;

    /// <summary>The dock's visible surface in screen pixels (the window around it is taller and transparent).</summary>
    internal Int32Rect SurfaceBounds()
    {
        var a = DockSurface.PointToScreen(new Point(0, 0));
        var b = DockSurface.PointToScreen(new Point(DockSurface.ActualWidth, DockSurface.ActualHeight));
        var (left, top) = (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
        return new((int)Math.Round(left), (int)Math.Round(top), (int)Math.Round(Math.Abs(b.X - a.X)), (int)Math.Round(Math.Abs(b.Y - a.Y)));
    }

    private static ScreenEdge ToScreenEdge(DockEdge edge) => edge switch { DockEdge.Top => ScreenEdge.Top, DockEdge.Left => ScreenEdge.Left, DockEdge.Right => ScreenEdge.Right, _ => ScreenEdge.Bottom };

    /// <summary>Reserves, moves or gives back the strip. <paramref name="notify"/> repositions the dock when Windows changed the strip on its own.</summary>
    private void SyncDockStrip(bool notify = false)
    {
        if (_source is null) return;
        if (_dockStrip is null)
        {
            _dockStrip = new AppBarReservation(this, DockStripSpec);
            _dockStrip.Changed += () => PositionDock();
        }
        _dockStrip.Update(notify);
    }

    /// <summary>Why the strip is (not) held: shown by the appbar check when it fails.</summary>
    internal string StripReason() => $"source={_source is not null}, session={_replacementSession is not null}, wanted={_replacementWanted}, visible={IsVisible}, autoHide={_preferences.Current.AutoHide}, depth={DockSurface.ActualHeight + DockSurface.Margin.Bottom}, reservation={_dockStrip is not null}";

    private AppBarReservation.Spec? DockStripSpec()
    {
        // The taskbar session reserves for itself (and while it waits for Explorer the dock keeps to the work area as before).
        if (_source is null || _replacementSession is not null || _replacementWanted || !IsVisible) return null;
        if (!AppBarReservation.ShouldReserve(_preferences.Current.AutoHide != AutoHideMode.Disabled, shown: true)) return null;
        var primary = Displays.Read().FirstOrDefault(display => display.Primary);
        if (primary.Handle == 0 || !Displays.TryGetAreas(primary.Handle, out var monitor, out _)) return null;
        var depth = DockSurface.ActualHeight + DockSurface.Margin.Bottom; // ActualHeight: Height is NaN unless the dock was sized by code
        if (double.IsNaN(depth) || depth <= 0) return null;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return new AppBarReservation.Spec(ToScreenEdge(Edge), monitor, (int)Math.Ceiling(depth * scale));
    }

    /// <summary>The work area the dock stands in: Windows' own, grown back out to the outer side of the dock's own strip (so the dock sits on its strip and does not climb above it).</summary>
    private Rect DockWorkArea()
    {
        var work = SystemParameters.WorkArea;
        return _dockStrip?.Reserved is { } strip ? ExpandToStrip(work, ToScreenEdge(Edge), strip, VisualTreeHelper.GetDpi(this).DpiScaleX) : work;
    }

    /// <summary>
    /// <paramref name="work"/> (device-independent units) grown to the outer side of <paramref name="strip"/> (pixels). The strip's outer side is an
    /// absolute position, so this gives the same answer before and after Windows has taken the strip out of the work area.
    /// </summary>
    internal static Rect ExpandToStrip(Rect work, ScreenEdge edge, Int32Rect strip, double scale)
    {
        if (scale <= 0) return work;
        var (left, top) = (work.Left, work.Top);
        var (right, bottom) = (work.Right, work.Bottom);
        switch (edge)
        {
            case ScreenEdge.Top: top = Math.Min(top, strip.Y / scale); break;
            case ScreenEdge.Left: left = Math.Min(left, strip.X / scale); break;
            case ScreenEdge.Right: right = Math.Max(right, (strip.X + strip.Width) / scale); break;
            default: bottom = Math.Max(bottom, (strip.Y + strip.Height) / scale); break;
        }
        return new Rect(left, top, right - left, bottom - top);
    }
}
