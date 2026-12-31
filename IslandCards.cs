using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// The island's live cards: at most three, then "+N", a button that lists them all until the panel closes. They are changed in place, so the keyboard focus and Narrator stay where
/// they are, and changes are announced politely. The cards take the focus only while the keyboard is in the island: a click
/// must not take it from the app being used.
/// </summary>
internal sealed class IslandCards : StackPanel
{
    /// <summary>The keyboard's focus on the black pill, for every control in the island.</summary>
    internal static readonly Style FocusRing = (Style)XamlReader.Parse(
        "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Setter Property='Control.Template'><Setter.Value>" +
        "<ControlTemplate><Rectangle Stroke='White' StrokeThickness='2' RadiusX='9' RadiusY='9' Margin='-2' SnapsToDevicePixels='True'/></ControlTemplate>" +
        "</Setter.Value></Setter></Style>");

    private readonly LiveActivities _board;
    private readonly Dictionary<string, Card> _views = [];
    private readonly Dictionary<string, LiveActivity> _said = [];
    private readonly StackPanel _list = new();
    private readonly TextBlock _count = Ui.Text("", 12, FontWeights.SemiBold, null, Brushes.White);
    private readonly Button _more;
    private bool _all;
    private readonly TextBlock _live = new() { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false };
    private readonly HashSet<string> _failed = [];
    private bool _open, _keyboard, _stale;

    /// <summary>The last card left while the keyboard was on it: the island takes the focus elsewhere.</summary>
    internal Action? NoCardLeft { get; set; }

    internal IslandCards(LiveActivities board)
    {
        _board = board;
        _count.FlowDirection = FlowDirection.LeftToRight; // "+2", not "2+", in Arabic
        _more = Ui.IconButton(_count, (_, _) => { _all = !_all; Update(); }, null, 44, 22);
        _more.FocusVisualStyle = FocusRing;
        _more.Focusable = false;
        _more.HorizontalAlignment = HorizontalAlignment.Center;
        _more.Margin = new Thickness(0, 4, 0, 0);
        // A long list scrolls instead of leaving the screen; the padding keeps the focus ring whole.
        Children.Add(new ScrollViewer
        {
            Content = _list,
            Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = SystemParameters.PrimaryScreenHeight / 2,
            Margin = new Thickness(-2, 0, -2, 0),
            Padding = new Thickness(2, 0, 2, 2)
        });
        Children.Add(_more);
        Children.Add(_live);
        _board.Changed += Changed;
        Update();
    }

    /// <summary>The island is off the screen (a full-screen app has it).</summary>
    internal bool Hidden { get; set; }

    /// <summary>The session is locked or the display is off.</summary>
    internal Func<bool> Paused { get; set; } = () => SessionPause.Paused;

    private bool Unseen => Hidden || Paused();

    /// <summary>The island is closing.</summary>
    internal void Detach() => _board.Changed -= Changed;

    /// <summary>With the panel open the cards show their buttons.</summary>
    internal bool Open
    {
        set
        {
            _open = value;
            if (!_open && _all)
            {
                _all = false;
                Changed();
            }
            foreach (var card in _views.Values) card.Show(_open, _keyboard);
        }
    }

    internal bool Keyboard
    {
        set
        {
            _keyboard = value;
            _more.Focusable = value;
            foreach (var card in _views.Values) card.Show(_open, _keyboard);
        }
    }

    internal bool FocusFirst() => _list.Children.Count > 0 && ((Card)_list.Children[0]).Focus();

    /// <summary>The time left and the progress move on.</summary>
    internal void Tick()
    {
        if (Unseen) return;
        if (_stale) Update();
        else Move();
    }

    // Cards nobody can see are not redrawn; the next tick that can be seen catches up.
    private void Changed()
    {
        if (Unseen) _stale = true;
        else Update();
    }

    private void Move()
    {
        var now = DateTimeOffset.Now;
        foreach (var card in _views.Values) card.Tick(now);
    }

    private void Update()
    {
        _stale = false;
        var focused = _keyboard && System.Windows.Input.Keyboard.FocusedElement is FrameworkElement element && IsAncestorOf(element) ? element : null;
        var (shown, more) = _board.Top();
        _all &= more > 0;
        if (_all) shown = _board.Cards;
        foreach (var (id, card) in _views.Where(v => shown.All(c => c.Id != v.Key)).ToList())
        {
            _views.Remove(id);
            _list.Children.Remove(card);
        }
        var at = 0;
        foreach (var activity in shown)
        {
            var card = _views.GetValueOrDefault(activity.Id) ?? new Card();
            try { card.Set(activity); }
            catch (Exception ex) // a feature's faulty card must not take the others, or a countdown's alarm, with it
            {
                if (_failed.Add(activity.Id)) AppLog.Write($"Island card {activity.Id} could not be shown: {ex.GetType().Name}");
                _views.Remove(activity.Id);
                _list.Children.Remove(card);
                continue;
            }
            if (_views.TryAdd(activity.Id, card)) card.Show(_open, _keyboard);
            if (_list.Children.IndexOf(card) != at)
            {
                _list.Children.Remove(card);
                _list.Children.Insert(at, card);
            }
            at++;
        }
        _count.Text = more == 0 ? "" : (_all ? "−" : "+") + more;
        _more.Visibility = more > 0 ? Visibility.Visible : Visibility.Collapsed;
        var label = _all ? UiText.Get("LiveActivitiesFewer") : UiText.Format("LiveActivitiesMore", more);
        AutomationProperties.SetName(_more, label);
        _more.ToolTip = label;
        FlowDirection = UiText.Current.FlowDirection;
        Move();

        // Moving or removing a card drops the keyboard focus: put it back, or on the first card when its card is gone.
        if (focused is not null)
        {
            if (IsAncestorOf(focused) && focused.Visibility == Visibility.Visible) focused.Focus();
            else if (!FocusFirst()) NoCardLeft?.Invoke();
        }

        var news = LiveActivities.News(_said, _board.Cards);
        if (news.Count == 0) return;
        _live.Text = ""; // two timers of one length read the same: the second is news too
        ScreenReader.Announce(_live, string.Join(". ", news), polite: true);
    }

    /// <summary>One card: icon, title, time left and buttons over a thin progress line. A UserControl, so that Narrator finds it.</summary>
    internal sealed class Card : UserControl
    {
        private readonly TextBlock _detail = Ui.Text("", 11, FontWeights.Normal, null, Brushes.White);
        private readonly ContentControl _icon = new() { Focusable = false, Width = 16, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _title = Ui.Text("", 12.5, FontWeights.SemiBold, null, Brushes.White);
        private readonly TextBlock _time = Ui.Text("", 13, FontWeights.SemiBold, null, Brushes.White);
        private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
        private readonly Border _track = new() { Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 3, 0, 0), Background = Ui.Solid(0x33, 255, 255, 255) };
        private readonly Border _fill = new() { Background = Brushes.White, CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Left };
        private LiveActivity? _card;
        private string? _namedTitle;
        private bool _keyboard, _focused;

        internal Card()
        {
            Focusable = false;
            FocusVisualStyle = FocusRing;
            MaxWidth = 340;
            Margin = new Thickness(0, 6, 0, 0);
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(_icon, Dock.Left);
            DockPanel.SetDock(_actions, Dock.Right);
            DockPanel.SetDock(_time, Dock.Right);
            _title.Margin = new Thickness(8, 0, 12, 0);
            _title.TextTrimming = TextTrimming.CharacterEllipsis;
            _title.VerticalAlignment = _time.VerticalAlignment = VerticalAlignment.Center;
            _time.FontFeatures();
            _time.FlowDirection = FlowDirection.LeftToRight;
            row.Children.Add(_icon);
            row.Children.Add(_actions);
            row.Children.Add(_time);
            row.Children.Add(_title);
            _detail.Margin = new Thickness(24, 1, 0, 0); // under the title: the icon's width and the gap
            _detail.Opacity = 0.7;
            _detail.TextTrimming = TextTrimming.CharacterEllipsis;
            _track.Child = _fill;
            _track.SizeChanged += (_, _) => Tick(DateTimeOffset.Now);
            Content = new StackPanel { Children = { row, _detail, _track } };
            GotKeyboardFocus += FocusMoved;
            LostKeyboardFocus += FocusMoved;
        }

        // The card's own focus, not a button's in it.
        private void FocusMoved(object sender, KeyboardFocusChangedEventArgs e)
        {
            _focused = e.NewFocus == this;
            _namedTitle = null;
            Tick(DateTimeOffset.Now);
        }

        internal void Set(LiveActivity card)
        {
            if (_card?.Icon != card.Icon)
                _icon.Content = Picture(card.Icon, 14);
            _card = card;
            _title.Text = card.Title;
            _detail.Text = card.Detail ?? "";
            _detail.Visibility = card.Detail is null ? Visibility.Collapsed : Visibility.Visible;

            // The buttons are reused: one that has the focus keeps it when Pause becomes Play.
            while (_actions.Children.Count > card.Actions.Count) _actions.Children.RemoveAt(_actions.Children.Count - 1);
            while (_actions.Children.Count < card.Actions.Count)
            {
                var button = Ui.IconButton(new Grid(), (sender, _) => ((sender as Button)?.Tag as Action)?.Invoke(), null, 28, 24);
                button.FocusVisualStyle = FocusRing;
                button.Focusable = _keyboard;
                _actions.Children.Add(button);
            }
            for (var i = 0; i < card.Actions.Count; i++)
            {
                var (action, button) = (card.Actions[i], (Button)_actions.Children[i]);
                button.Tag = action.Run;
                button.ToolTip = action.Name;
                AutomationProperties.SetName(button, action.Name);
                if (button.Uid == action.Icon) continue;
                button.Uid = action.Icon;
                button.Content = Picture(action.Icon, 11);
            }
        }

        internal void Show(bool open, bool keyboard)
        {
            _keyboard = keyboard;
            _actions.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Focusable = keyboard;
            foreach (Button button in _actions.Children) button.Focusable = keyboard;
        }

        internal void Tick(DateTimeOffset now)
        {
            if (_card is null) return;
            _time.Text = _card.Ends is { } end ? LiveActivities.TimeLeft(end - now) : "";
            var progress = _card.ProgressAt(now);
            _track.Visibility = progress is null ? Visibility.Collapsed : Visibility.Visible;
            _fill.Width = Math.Clamp(progress ?? 0, 0, 1) * _track.ActualWidth;
            // A screen reader reads the focused element's new name aloud: not every second.
            if (_focused && _namedTitle == _card.Title) return;
            _namedTitle = _card.Title;
            var name = _card.Detail is { } detail ? _card.Title + ", " + detail : _card.Title;
            AutomationProperties.SetName(this, _time.Text.Length == 0 ? name : name + ", " + _time.Text);
        }

        /// <summary>"Glyph…" icons are filled shapes, the others are drawn with a line. Neither is mirrored in Arabic.</summary>
        private static FrameworkElement Picture(string key, double size)
        {
            var picture = key.StartsWith("Glyph", StringComparison.Ordinal) ? Ui.Glyph(key, size, Brushes.White, null) : Ui.Icon(key, size + 1, Brushes.White, null);
            picture.FlowDirection = FlowDirection.LeftToRight;
            return picture;
        }
    }
}
