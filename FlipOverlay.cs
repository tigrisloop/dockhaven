using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// Shows the open windows on the monitor with the mouse, over a dimmed backdrop.
/// </summary>
internal sealed class FlipOverlay : Window
{
    private const double CardHeight = 1.35;
    private sealed class Card
    {
        public required AltTabSwitcher.Entry Entry;
        public required GeometryModel3D Model;
        public readonly ScaleTransform3D Scale = new();
        public readonly AxisAngleRotation3D Yaw = new(new Vector3D(0, 1, 0), 0);
        public readonly TranslateTransform3D Move = new();
        public BitmapSource? Shown;
        public BitmapSource? Icon;
        public double Aspect = 1.6; // width over height of the face, the window with its name below it
    }

    /// <summary>Program icons for the cards without a picture, by program path (loaded once).</summary>
    private static readonly Dictionary<string, BitmapSource?> Icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Card> _cards = [];
    private readonly AltTabGrid? _grid;
    internal int PreviewCount => _grid?.PreviewCount ?? _cards.Count(card => card.Shown is not null);
    private readonly string _style;
    private readonly bool _animate = SystemParameters.ClientAreaAnimation &&
        (Application.Current is not App app || app.FeaturePreferences.Current.Animate);
    private readonly Viewport3D _view = new() { ClipToBounds = false };
    private readonly Model3DGroup _group = new();
    private readonly AmbientLight _light = new(Colors.White);
    private readonly TextBlock _title = new() { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 900 };
    private readonly TextBlock _app = new() { FontSize = 14, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Action<int> _pick;
    private readonly Action<AltTabSwitcher.Entry> _close;
    private double _pos, _target;
    private long _last = System.Diagnostics.Stopwatch.GetTimestamp();
    internal Action<int>? Scroll { get; init; }

    internal FlipOverlay(List<AltTabSwitcher.Entry> items, string style, int selected, Action<int> pick, Action<AltTabSwitcher.Entry> close)
    {
        _style = style;
        _pick = pick;
        _close = close;
        _pos = _target = selected;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(0xC8, 12, 18, 31));
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Title = "Dockhaven Switcher";
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        SourceInitialized += (_, _) => Cover();
        MouseWheel += (_, e) => Scroll?.Invoke(e.Delta > 0 ? -1 : 1);
        Closed += (_, _) => CompositionTarget.Rendering -= Frame;

        if (style == "grid")
        {
            Title = UiText.Get("AltTabGrid");
            _grid = new AltTabGrid(items, selected, pick, close, by => Scroll?.Invoke(by), _animate);
            var layout = new Grid();
            layout.Children.Add(_grid);
            layout.Children.Add(new TextBlock
            {
                Text = DesktopWidgets.Desk.L("F: Pencere ara", "F to search windows", "اضغط F للبحث في النوافذ"),
                Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8), IsHitTestVisible = false
            });
            Content = layout;
            Loaded += (_, _) => CompositionTarget.Rendering += Frame;
            return;
        }

        foreach (var entry in items) _cards.Add(Build(entry));
        for (var i = 0; i < _cards.Count; i++) Place(_cards[i], i, _cards.Count);
        SortByDepth();
        RenderOptions.SetBitmapScalingMode(_view, BitmapScalingMode.HighQuality);
        _view.Camera = new PerspectiveCamera(new Point3D(0, 0.25, 4.6), new Vector3D(0, -0.06, -1), new Vector3D(0, 1, 0), 45);
        _view.Children.Add(new ModelVisual3D { Content = _group });
        var labels = new StackPanel();
        labels.Children.Add(_title);
        labels.Children.Add(_app);
        var grid = new Grid();
        grid.Children.Add(_view);
        grid.Children.Add(new Border
        {
            Child = labels, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromArgb(210, 23, 30, 45)), BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(24, 9, 24, 9),
            Margin = new Thickness(16, 0, 16, 20), IsHitTestVisible = false
        });
        _view.Margin = new Thickness(0, 0, 0, 94);
        _view.SizeChanged += (_, e) => _view.MaxWidth = Math.Max(1, e.NewSize.Height * 1.9);
        Content = grid;

        MouseLeftButtonUp += (_, e) => { if (Hit(e.GetPosition(_view)) is { } index) _pick(index); };
        MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle && Hit(e.GetPosition(_view)) is { } index) _close(_cards[index].Entry); };
        Loaded += (_, _) =>
        {
            CompositionTarget.Rendering += Frame;
            // Icons load after the first frame, one card at a time, so opening never waits for them.
            foreach (var card in _cards)
                if (card.Entry.Path is { } path)
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                    {
                        if (!IsVisible || GetIcon(path) is not { } icon) return;
                        SetFace(card, card.Entry.Picture, icon);
                        Place(card, _cards.IndexOf(card), _cards.Count);
                    });
        };
    }

    internal static BitmapSource? GetIcon(string path)
    {
        if (MacIconPack.Find(path, 192) is { } pack) return pack;
        if (Icons.TryGetValue(path, out var icon)) return icon;
        icon = MacIconPack.Masked(path, ApplicationIconProvider.GetForFile(path));
        if (!ShellHelper.IsStandIn(icon)) Icons[path] = icon;
        return icon;
    }

    /// <summary>Covers the monitor under the mouse without taking focus.</summary>
    internal static bool TestNoCover;

    private void Cover()
    {
        if (TestNoCover) return;
        var handle = new WindowInteropHelper(this).Handle;
        N.SetWindowLong(handle, -20, N.GetWindowLong(handle, -20) | 0x08000000 | 0x80);
        N.GetCursorPos(out var cursor);
        var info = new N.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<N.MonitorInfo>() };
        if (!N.GetMonitorInfo(N.MonitorFromPoint(cursor, 2), ref info)) return;
        var area = _grid is null ? info.Monitor : info.Work;
        N.SetWindowPos(handle, -1, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, 0x10 /* no activate */);
    }

    internal void MoveTo(int index)
    {
        _target = index;
        _grid?.MoveTo(index);
    }

    internal int VerticalStep(int direction) => _grid?.VerticalStep(direction) ?? direction;

    private static Card Build(AltTabSwitcher.Entry entry)
    {
        const double w = 0.5;
        var mesh = new MeshGeometry3D
        {
            Positions = [new Point3D(-w, -0.5, 0), new Point3D(w, -0.5, 0), new Point3D(w, 0.5, 0), new Point3D(-w, 0.5, 0)],
            TextureCoordinates = [new Point(0, 1), new Point(1, 1), new Point(1, 0), new Point(0, 0)],
            TriangleIndices = [0, 1, 2, 0, 2, 3]
        };
        var card = new Card { Entry = entry, Model = new GeometryModel3D { Geometry = mesh } };
        SetFace(card, entry.Picture, null);
        var transform = new Transform3DGroup();
        transform.Children.Add(card.Scale);
        transform.Children.Add(new RotateTransform3D(card.Yaw));
        transform.Children.Add(card.Move);
        card.Model.Transform = transform;
        return card;
    }

    /// <summary>Gives the card its face: the window with rounded corners and the app's name below it.</summary>
    private static void SetFace(Card card, BitmapSource? picture, BitmapSource? icon)
    {
        card.Icon = icon ??= card.Icon;
        var face = Face(card.Entry, picture, icon);
        var brush = new ImageBrush(face) { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality); // mipmaps keep it sharp at every card size
        brush.Freeze();
        var material = new DiffuseMaterial(brush); // the far side of the ring shows the window mirrored
        card.Model.Material = card.Model.BackMaterial = material;
        card.Shown = picture;
        card.Aspect = (double)face.PixelWidth / face.PixelHeight;
    }

    private const double FaceWidth = 960, FaceCorner = 28, FaceCaption = 76;

    /// <summary>
    /// What a card shows: the window's picture (or, with none, the program's icon and the window title on a dark card)
    /// with rounded corners, then the app's icon and name under it. The corners and the strip under the window are transparent.
    /// </summary>
    internal static BitmapSource Face(AltTabSwitcher.Entry entry, BitmapSource? picture, BitmapSource? icon)
    {
        var height = picture is { PixelWidth: > 0 } ? FaceWidth * picture.PixelHeight / picture.PixelWidth : FaceWidth / 1.6;
        height = Math.Clamp(Math.Round(height), 120, FaceWidth * 1.4);
        var total = (int)(height + FaceCaption);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var window = new Rect(0, 0, FaceWidth, height);
            dc.PushClip(new RectangleGeometry(window, FaceCorner, FaceCorner));
            if (picture is not null) dc.DrawImage(picture, window);
            else
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x24, 0x27, 0x33)), null, window);
                if (icon is not null) dc.DrawImage(icon, new Rect(FaceWidth / 2 - 96, height / 2 - 150, 192, 192));
                var title = Text(entry.Title, 40, Brushes.White, FaceWidth - 140);
                dc.DrawText(title, new Point((FaceWidth - title.Width) / 2, height / 2 + 66));
            }
            dc.Pop();
            var name = Text(entry.Process, 34, Brushes.White, FaceWidth - 200);
            var iconSize = icon is null ? 0 : 44.0;
            var left = (FaceWidth - name.Width - (icon is null ? 0 : iconSize + 12)) / 2;
            if (icon is not null) dc.DrawImage(icon, new Rect(left, height + (FaceCaption - iconSize) / 2, iconSize, iconSize));
            dc.DrawText(name, new Point(left + (icon is null ? 0 : iconSize + 12), height + (FaceCaption - name.Height) / 2));
        }
        var bitmap = new RenderTargetBitmap((int)FaceWidth, total, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;

        static FormattedText Text(string text, double size, Brush brush, double maxWidth) =>
            new(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), size, brush, 1.0)
            { MaxTextWidth = maxWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
    }

    internal static (double Width, double Height) CardSize(int width, int height)
    {
        var aspect = (double)width / height;
        return (Math.Min(aspect, 1.85), Math.Min(1, 1.85 / aspect));
    }

    private int? Hit(Point at)
    {
        int? found = null;
        VisualTreeHelper.HitTest(_view, null, result =>
        {
            if (result is RayMeshGeometry3DHitTestResult mesh)
            {
                var index = _cards.FindIndex(c => ReferenceEquals(c.Model, mesh.ModelHit));
                if (index >= 0) { found = index; return HitTestResultBehavior.Stop; }
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(at));
        return found;
    }

    // ---- Movement ------------------------------------------------------------------------------

    private void Frame(object? sender, EventArgs e)
    {
        if (_grid is not null)
        {
            _grid.RefreshPreviews();
            return;
        }

        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var dt = Math.Min(0.05, System.Diagnostics.Stopwatch.GetElapsedTime(_last, now).TotalSeconds);
        _last = now;
        var previous = _pos;
        _pos = !_animate || Math.Abs(_target - _pos) < 0.002
            ? _target : _pos + (_target - _pos) * (1 - Math.Exp(-dt * 21));
        var n = _cards.Count;
        for (var i = 0; i < n; i++)
        {
            var card = _cards[i];
            if (card.Entry.Picture is { } picture && picture != card.Shown)
            {
                SetFace(card, picture, null); // a fresh copy replaces the saved one
                Place(card, i, n);
            }
            else if (_pos != previous) Place(card, i, n);
        }
        if (_pos != previous) SortByDepth();
        var chosen = _cards[(((int)Math.Round(_target) % n) + n) % n].Entry;
        _title.Text = chosen.Title;
        _app.Text = chosen.Process;
    }

    /// <summary>Far cards first: the transparent corners and name strips of a near card must not hide the cards behind it.</summary>
    private void SortByDepth()
    {
        var ordered = _cards.OrderBy(card => card.Move.OffsetZ).Select(card => card.Model).ToList();
        if (_group.Children.Count == ordered.Count + 1 && ordered.Select((model, index) => ReferenceEquals(_group.Children[index + 1], model)).All(same => same)) return;
        _group.Children.Clear();
        _group.Children.Add(_light);
        foreach (var model in ordered) _group.Children.Add(model);
    }

    private void Place(Card card, int i, int n)
    {
        double rel = ((i - _pos) % n + n) % n; // 0..n
        double x, y = 0, z, yaw, scale = CardHeight;
        switch (_style)
        {
            case "fan":
            case "stack":
            {
                if (rel > n / 2.0) rel -= n;
                var distance = Math.Abs(rel);
                var fan = _style == "fan";
                x = rel * (fan ? 1.15 : 0.37);
                y = fan ? -distance * 0.25 : rel * 0.23;
                z = -distance * 0.52 + 0.45;
                yaw = fan ? Math.Clamp(-rel * 25, -65, 65) : -rel * 8;
                scale *= Math.Max(0.45, 1.12 - distance * 0.12);
                if (distance > 4.5) scale = 0;
                break;
            }
            case "cover":
            {
                if (rel > n / 2.0) rel -= n;
                var s = Math.Clamp(rel, -1, 1);
                x = s * 2.2 + (rel - s) * 0.55;
                z = -Math.Abs(s) * 0.9 - (Math.Abs(rel) - Math.Abs(s)) * 0.12 + (1 - Math.Abs(s)) * 0.5;
                yaw = -s * 62;
                if (Math.Abs(rel) > 5) scale = 0;
                break;
            }
            case "carousel":
            {
                if (rel > n / 2.0) rel -= n;
                var angle = rel * 2 * Math.PI / n;
                var radius = Math.Max(1.8, n * 0.3);
                x = Math.Sin(angle) * radius;
                z = (Math.Cos(angle) - 1) * radius;
                yaw = angle * 180 / Math.PI;
                scale = CardHeight * 0.85;
                break;
            }
            default: // Flip 3D: a stack that recedes up and to the right; the one in front leaves to the left
            {
                if (rel > n - 1) rel -= n;
                if (rel < 0) { x = rel * 4.5 - 0.65; y = -0.1; z = 0.3; yaw = -28; scale *= 0.92; }
                else { x = -0.65 + rel * 0.5; y = -0.1 + rel * 0.15; z = -rel * 0.95 + 0.3; yaw = -28; scale *= 0.92; }
                if (rel > 6) scale = 0;
                break;
            }
        }
        var size = CardSize((int)Math.Round(card.Aspect * 1000), 1000);
        card.Scale.ScaleX = Math.Max(0.0001, scale * size.Width);
        card.Scale.ScaleY = Math.Max(0.0001, scale * size.Height);
        card.Yaw.Angle = yaw;
        card.Move.OffsetX = x;
        card.Move.OffsetY = y;
        card.Move.OffsetZ = z;
    }
}
