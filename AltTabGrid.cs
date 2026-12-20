using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using Dockhaven.Services;

namespace Dockhaven;

internal sealed class AltTabGrid : DockPanel
{
    private sealed record Tile(AltTabSwitcher.Entry Entry, Border Frame, Image Preview, StackPanel Placeholder, Action RoundPreview);

    private readonly UniformGrid _cards = new();
    private readonly Grid _area = new();
    private readonly List<Tile> _tiles = [];
    private readonly TextBlock _pageNumber = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
    private readonly Button _previous;
    private readonly Button _next;
    private readonly IReadOnlyList<AltTabSwitcher.Entry> _items;
    private readonly Action<int> _pick;
    private readonly Action<AltTabSwitcher.Entry> _close;
    private readonly bool _animate;
    private int _selected;
    private int _page = -1;
    private int PageSize => _cards.Columns * _cards.Rows;
    internal int PreviewCount => _tiles.Count(tile => tile.Preview.Source is not null);

    internal AltTabGrid(IReadOnlyList<AltTabSwitcher.Entry> items, int selected,
        Action<int> pick, Action<AltTabSwitcher.Entry> close, Action<int> move, bool animate = false)
    {
        _animate = animate;
        _items = items;
        _pick = pick;
        _close = close;
        Margin = new Thickness(20, 16, 20, 36);
        UseLayoutRounding = true;
        Language = UiText.ContentLanguage;
        var title = new TextBlock
        {
            Text = UiText.Get("AltTabGrid"), FontSize = 22, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
            FlowDirection = UiText.Current.FlowDirection, Margin = new Thickness(0, 0, 0, 8)
        };
        title.Foreground = Brushes.White;
        SetDock(title, Dock.Top);
        Children.Add(title);

        var pager = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            FlowDirection = UiText.Current.FlowDirection, Margin = new Thickness(0, 8, 0, 0)
        };
        _previous = PageButton("DeskPrevious", -1);
        _next = PageButton("DeskNext", 1);
        _pageNumber.Foreground = Brushes.White;
        pager.Children.Add(_previous);
        pager.Children.Add(_pageNumber);
        pager.Children.Add(_next);
        SetDock(pager, Dock.Bottom);
        Children.Add(pager);

        _area.Children.Add(_cards);
        Children.Add(_area);
        _area.SizeChanged += (_, e) =>
        {
            var (columns, rows) = GridSize(e.NewSize, _items.Count);
            if (columns == _cards.Columns && rows == _cards.Rows) return;
            _cards.Columns = columns;
            _cards.Rows = rows;
            _cards.MaxWidth = columns * 416;
            _cards.MaxHeight = rows * 280;
            _page = -1;
            UpdatePage();
        };
        MoveTo(selected);

        Button PageButton(string key, int direction)
        {
            var label = UiText.Get(key);
            var right = (direction > 0) == (UiText.Current.FlowDirection == FlowDirection.LeftToRight);
            var button = new Button
            {
                Content = right ? "›" : "‹", FontSize = 17, Focusable = false, ToolTip = label,
                FlowDirection = FlowDirection.LeftToRight
            };
            AutomationProperties.SetName(button, label);
            button.SetResourceReference(StyleProperty, "WidgetPillButton");
            button.Click += (_, _) => move(Math.Min(_items.Count - 1, _selected + direction * PageSize) - _selected);
            return button;
        }
    }

    internal static (int Columns, int Rows) GridSize(Size available, int count)
    {
        var columns = Math.Min(count, Math.Clamp((int)(available.Width / 250), 1, 5));
        var rows = Math.Clamp((int)(available.Height / 170), 1, 4);
        return (columns, Math.Min(rows, (count + columns - 1) / columns));
    }

    internal void MoveTo(int index)
    {
        _selected = ((index % _items.Count) + _items.Count) % _items.Count;
        if (PageSize > 0) UpdatePage();
    }

    internal int VerticalStep(int direction)
    {
        var columns = Math.Max(1, _cards.Columns);
        var rows = (_items.Count + columns - 1) / columns;
        var row = (_selected / columns + direction + rows) % rows;
        return Math.Min(row * columns + _selected % columns, _items.Count - 1) - _selected;
    }

    private void UpdatePage()
    {
        var page = _selected / PageSize;
        var start = page * PageSize;
        if (page != _page)
        {
            _page = page;
            _cards.Children.Clear();
            _tiles.Clear();
            for (var index = start; index < Math.Min(start + PageSize, _items.Count); index++)
                _cards.Children.Add(BuildTile(index));
            _previous.IsEnabled = page > 0;
            _next.IsEnabled = start + PageSize < _items.Count;
            _previous.Opacity = _previous.IsEnabled ? 1 : 0.4;
            _next.Opacity = _next.IsEnabled ? 1 : 0.4;
            _pageNumber.Text = UiText.Format("DeskNumber", page + 1, (_items.Count - 1) / PageSize + 1);
            RefreshPreviews();
        }
        for (var i = 0; i < _tiles.Count; i++)
        {
            var frame = _tiles[i].Frame;
            var selected = start + i == _selected;
            frame.SetResourceReference(Border.BorderBrushProperty, selected ? "AccentBrush" : "StrokeSubtle");
            var opacity = selected ? 1 : 0.82;
            var previous = frame.Opacity;
            frame.Opacity = opacity;
            if (_animate && frame.IsLoaded && previous != opacity)
                frame.BeginAnimation(OpacityProperty, new DoubleAnimation(previous, opacity, TimeSpan.FromMilliseconds(120)) { FillBehavior = FillBehavior.Stop });
        }
    }

    private Border BuildTile(int index)
    {
        var item = _items[index];
        var button = new Button
        {
            Focusable = false, Cursor = Cursors.Hand, ToolTip = item.Title, Padding = new Thickness(8),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
        };
        button.SetResourceReference(StyleProperty, "CompactDockButton");
        AutomationProperties.SetName(button, item.Title);
        button.Click += (_, _) => _pick(index);
        button.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) _close(item); };

        var text = new TextBlock
        {
            Text = item.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            FlowDirection = UiText.Current.FlowDirection, Margin = new Thickness(2, 6, 2, 0)
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        SetDock(text, Dock.Bottom);
        var appName = new TextBlock
        {
            Text = item.Process, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis,
            FlowDirection = UiText.Current.FlowDirection, Margin = new Thickness(2, 0, 2, 0)
        };
        appName.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        SetDock(appName, Dock.Bottom);
        var icon = new Image { Width = 40, Height = 40, Visibility = Visibility.Collapsed };
        var placeholder = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        placeholder.Children.Add(icon);
        var app = new TextBlock
        {
            Text = item.Process, FontSize = 12, TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0)
        };
        app.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        placeholder.Children.Add(app);
        var preview = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
        // The picture keeps rounded corners: the clip follows the size the picture really takes inside its box.
        void RoundPreview()
        {
            if (preview.Source is not BitmapSource source || preview.ActualWidth <= 0 || source.PixelHeight == 0) return;
            var fit = Math.Min(preview.ActualWidth / source.PixelWidth, preview.ActualHeight / source.PixelHeight);
            var (width, height) = (source.PixelWidth * fit, source.PixelHeight * fit);
            preview.Clip = new RectangleGeometry(new Rect((preview.ActualWidth - width) / 2, (preview.ActualHeight - height) / 2, width, height), 10, 10);
        }
        preview.SizeChanged += (_, _) => RoundPreview();
        var content = new DockPanel { Children = { appName, text, new Grid { ClipToBounds = true, Children = { placeholder, preview } } } };
        button.Content = content;
        var frame = new Border
        {
            Margin = new Thickness(7), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(18),
            Child = button, ClipToBounds = true
        };
        frame.SetResourceReference(Border.BackgroundProperty, "SurfacePopup");
        _tiles.Add(new Tile(item, frame, preview, placeholder, RoundPreview));
        if (item.Picture is null && item.Path is { } path)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (!frame.IsLoaded || item.Picture is not null || FlipOverlay.GetIcon(path) is not { } source) return;
                icon.Source = source;
                icon.Visibility = Visibility.Visible;
            });
        return frame;
    }

    internal void RefreshPreviews()
    {
        foreach (var tile in _tiles)
        {
            if (tile.Entry.Picture is not { } picture || picture == tile.Preview.Source) continue;
            tile.Preview.Source = picture;
            tile.Placeholder.Visibility = Visibility.Collapsed;
            tile.RoundPreview();
        }
    }
}
