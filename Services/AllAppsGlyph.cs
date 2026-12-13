using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dockhaven.Services;

/// <summary>The nine colored squares of the All Apps button, shared by the full dock (MainWindow.xaml) and the compact dock.</summary>
internal static class AllAppsGlyph
{
    /// <summary>Square colors, row by row. MainWindow.xaml repeats these values; change both together.</summary>
    internal static readonly string[] Colors =
        ["#FFFF5F57", "#FFFFBD2E", "#FF28C840", "#FF0A84FF", "#FFBF5AF2", "#FFFF375F", "#FF64D2FF", "#FFFFD60A", "#FF30D158"];

    internal static FrameworkElement Create()
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        double[] origin = [2, 9.25, 16.5];
        for (var i = 0; i < Colors.Length; i++)
        {
            var square = new Rectangle
            {
                Width = 5.5, Height = 5.5, RadiusX = 1.6, RadiusY = 1.6,
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Colors[i]))
            };
            Canvas.SetLeft(square, origin[i % 3]);
            Canvas.SetTop(square, origin[i / 3]);
            canvas.Children.Add(square);
        }
        return new Viewbox { Stretch = Stretch.Uniform, Child = canvas };
    }
}
