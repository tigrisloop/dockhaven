using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Dockhaven.Services;

/// <summary>
/// The Quick Note hot corner: where its tile and its new note stand. The tile lifts out of the corner and a click on it opens a new
/// note in the notes widget. It never takes focus, and <see cref="HotCornerHost"/> takes it away again.
/// </summary>
internal sealed class QuickNoteCorner : Window
{
    internal const string Action = "quicknote";
    private const double TileSize = 56;

    /// <summary>Where the tile stands, in screen pixels.</summary>
    internal Int32Rect Area { get; }
    internal Corner Corner { get; }

    internal QuickNoteCorner(Corner corner, Int32Rect screen, double dpiScale, bool animate, Action click)
    {
        Corner = corner;
        Area = TileRect(corner, screen, (int)Math.Round(TileSize * dpiScale));
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = Height = TileSize;
        Left = Area.X / dpiScale;
        Top = Area.Y / dpiScale;
        Language = UiText.ContentLanguage;
        Title = UiText.Get("HotAction_" + Action);
        Content = Tile(corner, animate, click);
    }

    internal static Button Tile(Corner corner, bool animate, Action click)
    {
        var icon = Dockhaven.Widgets.Ui.Icon("IconEdit", 22);
        // Only the side that faces the screen is rounded: the tile fills the corner pixel, so a click in the very corner lands on it.
        var face = new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(corner == Corner.BottomRight ? 18 : 0, corner == Corner.BottomLeft ? 18 : 0,
            corner == Corner.TopLeft ? 18 : 0, corner == Corner.TopRight ? 18 : 0));
        face.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        face.SetResourceReference(Border.BackgroundProperty, "WidgetPopupFill");
        face.SetResourceReference(Border.BorderBrushProperty, "TextSecondary");
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        face.AppendChild(content);
        var tile = new Button
        {
            Width = TileSize, Height = TileSize, Content = icon, Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = UiText.Get("HotAction_" + Action), Template = new ControlTemplate(typeof(Button)) { VisualTree = face }
        };
        AutomationProperties.SetName(tile, (string)tile.ToolTip);
        tile.Click += (_, _) => click();
        if (animate)
        {
            var lift = new TranslateTransform();
            tile.RenderTransform = lift;
            lift.BeginAnimation(TranslateTransform.XProperty, Motion.FromTo(corner is Corner.TopLeft or Corner.BottomLeft ? -TileSize : TileSize, 0, 160));
            lift.BeginAnimation(TranslateTransform.YProperty, Motion.FromTo(corner is Corner.TopLeft or Corner.TopRight ? -TileSize : TileSize, 0, 160));
        }
        return tile;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        // Tool window that never activates: clicking it takes focus from nobody, and Alt+Tab does not list it.
        SetWindowLongPtr(handle, -20, new nint(GetWindowLongPtr(handle, -20).ToInt64() | 0x00000080 | 0x08000000));
        Displays.Move(handle, Area);
    }

    internal static Int32Rect TileRect(Corner corner, Int32Rect screen, int size) => new(
        corner is Corner.TopLeft or Corner.BottomLeft ? screen.X : screen.X + screen.Width - size,
        corner is Corner.TopLeft or Corner.TopRight ? screen.Y : screen.Y + screen.Height - size,
        size, size);

    /// <summary>The corner the pointer counts as being in while the tile of <paramref name="shown"/> stands: the whole tile is part of it.</summary>
    internal static Corner Hit(Corner shown, Int32Rect tile, int x, int y, Corner hit) =>
        x >= tile.X && x < tile.X + tile.Width && y >= tile.Y && y < tile.Y + tile.Height ? shown
        // Outside the tile, the same corner can only be that of another display: another visit.
        : hit == shown ? Corner.None : hit;

    /// <summary>
    /// The free place for a new note that is closest to the corner (bottom right when no corner was used): along that edge first, then
    /// the next column. A full screen puts it in the corner itself.
    /// </summary>
    internal static Point Spot(Corner corner, Rect area, Size size, double gap, IReadOnlyList<Rect> taken)
    {
        var left = corner is Corner.TopLeft or Corner.BottomLeft;
        var top = corner is Corner.TopLeft or Corner.TopRight;
        Point At(int column, int row) => new(
            left ? area.Left + gap + column * (size.Width + gap) : area.Right - gap - size.Width - column * (size.Width + gap),
            top ? area.Top + gap + row * (size.Height + gap) : area.Bottom - gap - size.Height - row * (size.Height + gap));
        for (var column = 0; (column + 1) * (size.Width + gap) <= area.Width; column++)
            for (var row = 0; (row + 1) * (size.Height + gap) <= area.Height; row++)
            {
                var spot = At(column, row);
                if (!taken.Any(other => other.IntersectsWith(new Rect(spot, size)))) return spot;
            }
        return At(0, 0);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
