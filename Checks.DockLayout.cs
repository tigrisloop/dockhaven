using System.IO;
using System.Windows;
using Dockhaven.Models;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckDockLayouts(App app, TextWriter log)
    {
        app.Change(() => app.Prefs.AdvancedDock = true);
        var dock = app.FeatureDock ?? throw new InvalidOperationException("The full dock did not start.");
        var saved = app.FeaturePreferences.Current;
        try
        {
            foreach (var edge in Enum.GetValues<DockEdge>())
            foreach (var placement in Enum.GetValues<WidgetPlacement>())
            {
                if (app.FeaturePreferences.Save(saved with { Edge = edge, WidgetPlacement = placement }) is { } error)
                    throw new InvalidOperationException(error);
                await Task.Delay(200);
                dock.UpdateLayout();
                var vertical = edge is DockEdge.Left or DockEdge.Right;
                var surface = dock.DockSurface;
                var screenSpan = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight))
                    - surface.PointToScreen(new Point());
                if (!surface.IsVisible || vertical != (Math.Abs(screenSpan.Y) > Math.Abs(screenSpan.X)))
                    throw new InvalidOperationException($"The dock did not lay out {edge}, {placement}.");
                if (placement == WidgetPlacement.TopBar)
                {
                    if (dock.WidgetHost.IsVisible || !app.Windows.OfType<TopBarWindow>().Any(bar => bar.IsVisible))
                        throw new InvalidOperationException($"The separate widgets bar did not appear for {edge}.");
                }
                else
                {
                    var apps = dock.StartButton.TranslatePoint(new Point(), surface);
                    var widgets = dock.WidgetHost.TranslatePoint(new Point(), surface);
                    var before = widgets.X < apps.X;
                    if (!dock.WidgetHost.IsVisible || before != (placement == WidgetPlacement.DockLeft))
                        throw new InvalidOperationException($"The inline widgets were misplaced for {edge}, {placement}.");
                }
                log.WriteLine($"PASS {edge} dock, {placement} widgets, {surface.ActualWidth:F0} × {surface.ActualHeight:F0} DIP.");
            }
        }
        finally { app.FeaturePreferences.Save(saved); }
    }
}
