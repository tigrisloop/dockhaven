using System.Windows;
using System.Windows.Media;
using Dockhaven.Models;

namespace Dockhaven.Services;

internal enum SystemIcon { Start, Apps, Notifications }

/// <summary>
/// The pictures of the dock's own three buttons (Start, All apps, Notifications). The choice is kept with the custom app icons
/// (<see cref="DockSettings.CustomIcons"/>, under a "dockhaven:" key), so it is saved and backed up with them. A value is
/// "classic", "drawn:name", "pack:name" (GoldenGate) or a picture file; none, or one that no longer works, means the default:
/// the drawn GoldenGate style icon with the icon pack on, the classic look with it off.
/// </summary>
internal static class SystemIcons
{
    internal const string Classic = "classic";

    internal static string Key(SystemIcon icon) => "dockhaven:" + icon.ToString().ToLowerInvariant();

    /// <summary>What the picker offers before "all pack icons", best first. The first one is the default with the pack on.</summary>
    internal static IReadOnlyList<string> Candidates(SystemIcon icon) => icon switch
    {
        SystemIcon.Start => ["drawn:start", "drawn:start-light", "pack:filee", "pack:appgrid", Classic],
        SystemIcon.Apps => ["drawn:apps", "drawn:apps-blue", "pack:psw", "pack:appgrid", Classic],
        _ => ["drawn:bell", "drawn:bell-light", "pack:knotify", Classic]
    };

    internal static string Default(SystemIcon icon, bool packOn) => packOn ? Candidates(icon)[0] : Classic;

    /// <summary>The saved choice, or the default.</summary>
    internal static string Chosen(SystemIcon icon, IReadOnlyDictionary<string, string>? icons, bool packOn) =>
        CustomDockIcons.PathFor(icons, Key(icon)) is { Length: > 0 } value ? value : Default(icon, packOn);

    /// <summary>The picture for one choice, or null when it cannot be shown (unknown name, missing file).</summary>
    internal static ImageSource? Picture(SystemIcon icon, string choice, int pixels = MacIconPack.DefaultPixels)
    {
        if (choice == Classic) return ClassicArt(icon);
        if (choice.StartsWith("drawn:", StringComparison.Ordinal))
            return Candidates(icon).Contains(choice) ? Drawn(choice[6..], ThemeManager.CurrentTheme == AppTheme.Light) : null;
        if (choice.StartsWith("pack:", StringComparison.Ordinal)) return MacIconPack.Named(choice[5..], pixels);
        return CustomDockIcons.Read(choice, pixels);
    }

    /// <summary>The button's picture. Classic art fills the whole tile; the others sit on it like app icons.</summary>
    internal static (ImageSource Image, bool Classic) Resolve(SystemIcon icon, IReadOnlyDictionary<string, string>? icons, bool packOn, int pixels = MacIconPack.DefaultPixels)
    {
        var choice = Chosen(icon, icons, packOn);
        if (Picture(icon, choice, pixels) is { } picture) return (picture, choice == Classic);
        choice = Default(icon, packOn);
        return (Picture(icon, choice, pixels)!, choice == Classic);
    }

    private static ImageSource ClassicArt(SystemIcon icon)
    {
        if (icon == SystemIcon.Start) return BrandIcons.Start;
        var art = new DrawingGroup();
        if (icon == SystemIcon.Apps)
        {
            art.Children.Add(Shape(new RectangleGeometry(new Rect(0.5, 0.5, 99, 99), 26, 26), Gradient("#8E8E99", "#4B4B55", 1), "#40FFFFFF", 2));
            string[] colors = ["#FF5F57", "#FFBD2E", "#28C840", "#0A84FF", "#BF5AF2", "#FF375F", "#64D2FF", "#FFD60A", "#30D158"];
            double[] at = [17, 40.9, 64.8];
            for (var i = 0; i < 9; i++) art.Children.Add(Square(at[i % 3], at[i / 3], 18.2, 5.3, Solid(colors[i])));
        }
        else
        {
            art.Children.Add(Shape(new RectangleGeometry(new Rect(0.5, 0.5, 99, 99), 26, 26), Gradient("#4A4A50", "#1F1F23"), "#33FFFFFF", 2));
            var bell = Geometry.Parse("M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9 M10.3 21a1.94 1.94 0 0 0 3.4 0").Clone();
            bell.Transform = new MatrixTransform(2.45, 0, 0, 2.45, 20.6, 20.6);
            var pen = new Pen(Solid("#F2FFFFFF"), 4.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            art.Children.Add(new GeometryDrawing(null, pen, bell));
        }
        return Frozen(art);
    }

    /// <summary>Vector art in the GoldenGate shape: a full rounded tile with a soft gradient and a bright rim, for light and dark.</summary>
    private static ImageSource Drawn(string name, bool light)
    {
        var (top, bottom) = name switch
        {
            "start" => light ? ("#5CC8FF", "#0A66E8") : ("#3FA9F5", "#0A3FA8"),
            "apps-blue" => light ? ("#7B8CFF", "#3B3FD0") : ("#5560D8", "#23256E"),
            "bell" => light ? ("#FF7A6B", "#E8252B") : ("#FF5A52", "#B3121F"),
            _ => light ? ("#FFFFFF", "#D9DCE3") : ("#45464E", "#17181C")
        };
        var art = new DrawingGroup();
        var tile = new RectangleGeometry(new Rect(0, 0, 100, 100), 22.5, 22.5);
        art.Children.Add(Shape(tile, Gradient(top, bottom)));
        // The rim light of the pack's tiles: bright at the top edge, gone at the bottom.
        var rim = new Pen(Gradient(light ? "#E6FFFFFF" : "#70FFFFFF", "#10FFFFFF"), 1.6);
        art.Children.Add(new GeometryDrawing(null, rim, new RectangleGeometry(new Rect(0.8, 0.8, 98.4, 98.4), 21.7, 21.7)));
        switch (name)
        {
            case "start" or "start-light":
                var panes = name == "start" ? Gradient("#FFFFFF", "#DCEEFF") : Gradient("#4FC3FF", "#0A6CEB");
                foreach (var (x, y) in new[] { (22, 22), (52, 22), (22, 52), (52, 52) }) art.Children.Add(Square(x, y, 26, 6, panes));
                break;
            case "apps":
                (string, string)[] colors =
                [
                    ("#FF8A80", "#F0342C"), ("#FFD667", "#FF9500"), ("#6BE585", "#1FA83C"),
                    ("#64B5FF", "#0A6CEB"), ("#D99BFF", "#9C3FD9"), ("#FF85AE", "#E8265C"),
                    ("#8CE4FF", "#1FA6D8"), ("#FFE873", "#F5B800"), ("#B5BAC6", "#6E7380")
                ];
                for (var i = 0; i < 9; i++)
                    art.Children.Add(Square(17 + i % 3 * 24, 17 + i / 3 * 24, 18, 5, Gradient(colors[i].Item1, colors[i].Item2)));
                break;
            case "apps-blue":
                var white = Gradient("#FFFFFF", "#DDE2FF");
                for (var i = 0; i < 9; i++) art.Children.Add(Shape(new EllipseGeometry(new Point(26 + i % 3 * 24, 26 + i / 3 * 24), 8.5, 8.5), white));
                break;
            default:
                var bell = name == "bell" ? Gradient("#FFFFFF", "#FFE3E0") : Gradient("#FFB340", "#FF453A");
                art.Children.Add(Shape(Geometry.Parse("M50,21 C36,21 29,32 29,45 C29,58 25,63 21,67 C18.5,70 20,73.5 24,73.5 L76,73.5 C80,73.5 81.5,70 79,67 C75,63 71,58 71,45 C71,32 64,21 50,21 Z"), bell));
                art.Children.Add(Shape(new EllipseGeometry(new Point(50, 20), 5, 5), bell));
                art.Children.Add(Shape(Geometry.Parse("M41,77.5 C42,83 45.5,86 50,86 C54.5,86 58,83 59,77.5 Z"), bell));
                break;
        }
        // The pack's tiles leave a margin in their square: the same one here, or these three look bigger than the app icons.
        art.Transform = new MatrixTransform(0.93, 0, 0, 0.93, 3.5, 3.5);
        var icon = new DrawingGroup();
        icon.Children.Add(Shape(new RectangleGeometry(new Rect(0, 0, 100, 100)), Brushes.Transparent));
        icon.Children.Add(art);
        return Frozen(icon);
    }

    private static ImageSource Frozen(Drawing art)
    {
        var image = new DrawingImage(art);
        image.Freeze();
        return image;
    }

    private static GeometryDrawing Square(double x, double y, double size, double radius, Brush fill) =>
        Shape(new RectangleGeometry(new Rect(x, y, size, size), radius, radius), fill);

    private static GeometryDrawing Shape(Geometry shape, Brush fill, string? edge = null, double width = 0) =>
        new(fill, edge is null ? null : new Pen(Solid(edge), width), shape);

    private static SolidColorBrush Solid(string color) => new((Color)ColorConverter.ConvertFromString(color));

    private static LinearGradientBrush Gradient(string top, string bottom, double slant = 0) =>
        new((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(bottom), new Point(0, 0), new Point(slant, 1));
}
