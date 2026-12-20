using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// The lyrics of the music card. Its face: the lines glide up as the song goes on, the line being sung grows and lights, the lines
/// around it fade by distance, an "enhanced" line lights word by word, a click on a line jumps there, and the timing can be moved up
/// to 5 s either way for a song. The card's front also shows the line being sung, one line, changing with a soft slide.
/// </summary>
public sealed partial class MediaWidget
{
    private static readonly Brush LitWord = Brushes.White, DimWord = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255));

    private Grid? _lyricsView;
    private Grid? _lyricsHost;
    private StackPanel? _lyricsList;
    private readonly TranslateTransform _lyricShift = new();
    private TextBlock? _lyricsStatus, _offsetText, _cardLine;
    private Border? _cardLineHost;
    private Button? _lyricsButton;
    private bool _lyricsOpen;
    private string? _lyricsKey;
    private Lyrics.Line[] _lyricLines = [];
    private readonly List<TextBlock> _lyricBlocks = [];
    private int _lyricIndex = -2, _litWords = -1;
    private double _lyricOffset;
    private DispatcherTimer? _lyricTimer;

    private static bool LyricAnimations => SystemParameters.ClientAreaAnimation && (Application.Current is not App app || app.FeaturePreferences.Current.Animate);

    private Grid BuildLyrics()
    {
        var back = Ui.IconButton(Ui.Icon("IconChevronLeft", 12), (_, _) => ShowLyrics(false), UiText.Get("MediaLyricsBack"), 28, 26);
        var title = Ui.Text(UiText.Get("MediaLyrics"), 13, FontWeights.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        // Timing for this song: earlier / later in half-second steps.
        var later = Ui.IconButton(Ui.Text("+", 14, FontWeights.SemiBold), (_, _) => MoveOffset(LyricOffsets.Step), UiText.Get("LyricsLater"), 26, 26);
        _offsetText = Ui.Text("", 11, brushKey: "TextSecondary");
        _offsetText.VerticalAlignment = VerticalAlignment.Center;
        _offsetText.MinWidth = 38;
        _offsetText.TextAlignment = TextAlignment.Center;
        var earlier = Ui.IconButton(Ui.Text("−", 14, FontWeights.SemiBold), (_, _) => MoveOffset(-LyricOffsets.Step), UiText.Get("LyricsEarlier"), 26, 26);
        var timing = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight };
        timing.Children.Add(earlier);
        timing.Children.Add(_offsetText);
        timing.Children.Add(later);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(timing, Dock.Right);
        header.Children.Add(back);
        header.Children.Add(timing);
        header.Children.Add(title);

        _lyricsList = new StackPanel { RenderTransform = _lyricShift, VerticalAlignment = VerticalAlignment.Top };
        _lyricsHost = new Grid { ClipToBounds = true, Background = Brushes.Transparent };
        _lyricsHost.Children.Add(_lyricsList);
        // Lines melt away at the top and the bottom instead of being cut.
        _lyricsHost.OpacityMask = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, 0), new(Colors.Black, 0.12), new(Colors.Black, 0.86), new(Colors.Transparent, 1)
        }, new Point(0, 0), new Point(0, 1));
        _lyricsHost.SizeChanged += (_, _) => { if (_lyricIndex >= 0) CenterLine(_lyricIndex, animate: false); };
        _lyricsStatus = Ui.Text("", 12, brushKey: "TextSecondary");
        _lyricsStatus.TextWrapping = TextWrapping.Wrap;
        _lyricsStatus.HorizontalAlignment = HorizontalAlignment.Center;
        _lyricsStatus.VerticalAlignment = VerticalAlignment.Center;
        var view = new Grid { Visibility = Visibility.Collapsed };
        view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        view.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_lyricsHost, 1);
        Grid.SetRow(_lyricsStatus, 1);
        view.Children.Add(header);
        view.Children.Add(_lyricsHost);
        view.Children.Add(_lyricsStatus);
        _lyricTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _lyricTimer.Tick += (_, _) => FollowLyrics(SongPosition());
        return _lyricsView = view;
    }

    /// <summary>The one line of the card's front: what is being sung now.</summary>
    private Border BuildCardLine()
    {
        _cardLine = Ui.Text("", 12.5, FontWeights.SemiBold);
        _cardLine.TextTrimming = TextTrimming.CharacterEllipsis;
        _cardLine.HorizontalAlignment = HorizontalAlignment.Center;
        _cardLine.RenderTransform = new TranslateTransform();
        _cardLineHost = new Border { Child = _cardLine, Height = 22, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed, ClipToBounds = true };
        return _cardLineHost;
    }

    private void ShowLyrics(bool on)
    {
        if (_front is null || _lyricsView is null || on == _lyricsOpen) return;
        if (on && !Lyrics.Enabled && !AskForLyrics()) return;
        if (_flipped) Flip(animate: false);
        _lyricsOpen = on;
        if (on)
        {
            _lyricsView.Height = _front.ActualHeight; // the card keeps its size
            _front.Visibility = Visibility.Hidden;
            _lyricsView.Visibility = Visibility.Visible;
            WheelHook(true);
            LoadLyrics();
        }
        else
        {
            _front.Visibility = Visibility.Visible;
            _lyricsView.Visibility = Visibility.Collapsed;
            WheelHook(false);
        }
        UpdateLyricTimer();
    }

    /// <summary>
    /// Lyrics are off on a new install: the first press of the lyrics button says where the words go and asks once. Returns true
    /// when lyrics are on now. A "not now" is remembered (Settings still has the switch).
    /// </summary>
    private bool AskForLyrics()
    {
        if (Application.Current is not App app || app.FeaturePreferences.Current.LyricsAsked) return false;
        var yes = GlassDialog.Confirm(UiText.Get("LyricsAskTitle"), UiText.Get("LyricsAskText"), UiText.Get("LyricsAskYes"), UiText.Get("LyricsAskNo"), defaultYes: false, owner: null);
        var features = app.FeaturePreferences;
        if (features.Save(features.Current with { ShowLyrics = yes, LyricsAsked = true }) is not null) return false;
        Lyrics.Enabled = yes;
        RefreshLyrics();
        return yes;
    }

    /// <summary>Called whenever the card is filled: shows or hides the button, and follows a song change.</summary>
    private void RefreshLyrics()
    {
        if (_lyricsButton is null) return;
        var asked = Application.Current is not App app || app.FeaturePreferences.Current.LyricsAsked;
        // A new install shows the button once so the question can be asked; after an answer it follows the setting.
        _lyricsButton.Visibility = Lyrics.Enabled || !asked ? Visibility.Visible : Visibility.Collapsed;
        if (_lyricsOpen && !Lyrics.Enabled) ShowLyrics(false);
        if (Lyrics.Enabled && (CardOpen || _lyricsOpen)) LoadLyrics();
        else if (!Lyrics.Enabled) ClearLyrics();
        UpdateLyricTimer();
    }

    private void ClearLyrics()
    {
        _lyricsKey = null;
        _lyricLines = [];
        _lyricBlocks.Clear();
        _lyricIndex = -2;
        _lyricsList?.Children.Clear();
        if (_cardLineHost is not null) _cardLineHost.Visibility = Visibility.Collapsed;
    }

    /// <summary>The fast timer runs only while lyrics are showing and the song is playing.</summary>
    private void UpdateLyricTimer()
    {
        if (_lyricTimer is null) return;
        var showing = CardOpen && _lyricLines.Length > 0 && _lyricLines[0].Seconds >= 0 && _playing;
        if (showing && !_lyricTimer.IsEnabled) _lyricTimer.Start();
        else if (!showing && _lyricTimer.IsEnabled) _lyricTimer.Stop();
    }

    private double SongPosition()
    {
        try
        {
            if (_session?.GetTimelineProperties() is { } timeline)
            {
                var position = (timeline.Position - timeline.StartTime).TotalSeconds;
                if (_playing) position += (DateTimeOffset.Now - timeline.LastUpdatedTime).TotalSeconds;
                return Math.Max(0, position);
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        return 0;
    }

    private void MoveOffset(double by)
    {
        _lyricOffset = LyricOffsets.Clamp(_lyricOffset + by);
        LyricOffsets.Set(_title.Text, _artist.Text, _lyricOffset);
        ShowOffset();
        FollowLyrics(SongPosition());
    }

    private void ShowOffset() => _offsetText!.Text = UiText.Format("LyricsOffsetValue", _lyricOffset.ToString("+0.0;-0.0;0.0", System.Globalization.CultureInfo.InvariantCulture));

    private async void LoadLyrics()
    {
        var title = _title.Text;
        var artist = _artist.Text;
        var key = $"{title}|{artist}|{_album}";
        if (key == _lyricsKey) return;
        _lyricsKey = key;
        _lyricLines = [];
        _lyricBlocks.Clear();
        _lyricIndex = -2;
        _litWords = -1;
        _lyricsList!.Children.Clear();
        _lyricShift.BeginAnimation(TranslateTransform.YProperty, null);
        _lyricShift.Y = 0;
        if (_cardLineHost is not null) _cardLineHost.Visibility = Visibility.Collapsed;
        _lyricOffset = LyricOffsets.Get(title, artist);
        ShowOffset();
        _lyricsStatus!.Text = UiText.Get("MediaLyricsSearching");
        if (_session is null || string.IsNullOrWhiteSpace(title)) { _lyricsStatus.Text = UiText.Get("MediaLyricsNone"); return; }
        double length = 0;
        try { if (_session.GetTimelineProperties() is { } t) length = (t.EndTime - t.StartTime).TotalSeconds; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        var lines = await Lyrics.FindAsync(title, artist, _album, length);
        if (key != _lyricsKey) return; // another song started meanwhile
        _lyricLines = lines;
        if (lines.Length == 0)
        {
            _lyricsKey = null; // look again next time (it may only have been the network)
            _lyricsStatus.Text = UiText.Get("MediaLyricsNone");
            return;
        }
        _lyricsStatus.Text = "";
        var synced = lines[0].Seconds >= 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var text = line.Text.Length > 0 ? line.Text : "♪";
            var block = Ui.Text(text, 16, FontWeights.SemiBold);
            block.TextWrapping = TextWrapping.Wrap;
            block.Margin = new Thickness(4, 6, 4, 6);
            block.FlowDirection = Lyrics.IsRightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight; // aligned with its own language
            block.RenderTransformOrigin = new Point(block.FlowDirection == FlowDirection.RightToLeft ? 1 : 0, 0.5);
            block.RenderTransform = new ScaleTransform(synced ? 0.9 : 1, synced ? 0.9 : 1);
            block.Opacity = synced ? 0.4 : 0.9;
            if (synced)
            {
                block.Cursor = Cursors.Hand;
                var seconds = line.Seconds;
                block.MouseLeftButtonUp += async (_, e) => { e.Handled = true; await SeekTo(TimeSpan.FromSeconds(Math.Max(0, seconds - _lyricOffset))); };
            }
            _lyricBlocks.Add(block);
            _lyricsList.Children.Add(block);
        }
        if (_cardLineHost is not null) _cardLineHost.Visibility = synced ? Visibility.Visible : Visibility.Collapsed;
        UpdateLyricTimer();
        FollowLyrics(SongPosition());
    }

    /// <summary>Lights the line being sung, fades the others by distance and glides the list so the line sits in the upper middle.</summary>
    private void FollowLyrics(double position)
    {
        if (_lyricLines.Length == 0 || _lyricLines[0].Seconds < 0) return;
        var time = position + _lyricOffset + 0.25;
        var index = Lyrics.IndexAt(_lyricLines, time);
        if (index != _lyricIndex)
        {
            var first = _lyricIndex == -2;
            _lyricIndex = index;
            _litWords = -1;
            if (_lyricsOpen || first) StyleLines(index, animate: !first && LyricAnimations && _lyricsOpen);
            if (index >= 0 && _lyricsOpen) CenterLine(index, animate: !first && LyricAnimations);
            ShowCardLine(index >= 0 ? _lyricLines[index].Text : "", animate: !first && LyricAnimations);
        }
        if (index >= 0 && _lyricsOpen && _lyricLines[index].Words is not null) LightWords(index, time);
    }

    private void StyleLines(int active, bool animate)
    {
        for (var i = 0; i < _lyricBlocks.Count; i++)
        {
            var distance = active < 0 ? i + 1 : Math.Abs(i - active);
            var opacity = distance == 0 ? 1 : Math.Max(0.16, 0.5 - 0.1 * (distance - 1));
            var scale = distance == 0 ? 1.0 : 0.9;
            var block = _lyricBlocks[i];
            var transform = (ScaleTransform)block.RenderTransform;
            if (animate)
            {
                var length = TimeSpan.FromMilliseconds(distance == 0 ? 320 : 380);
                block.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(opacity, length) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                var grow = new DoubleAnimation(scale, length) { EasingFunction = new BackEase { Amplitude = 0.25, EasingMode = EasingMode.EaseOut } };
                transform.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                transform.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            }
            else
            {
                block.BeginAnimation(UIElement.OpacityProperty, null);
                transform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                transform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                block.Opacity = opacity;
                transform.ScaleX = transform.ScaleY = scale;
            }
            if (distance != 0 && block.Inlines.Count > 0) { block.Inlines.Clear(); block.Text = LineText(i); }
        }
    }

    private string LineText(int index) => _lyricLines[index].Text.Length > 0 ? _lyricLines[index].Text : "♪";

    /// <summary>Word by word: the words that have started are white, the rest dim (enhanced LRC only).</summary>
    private void LightWords(int index, double time)
    {
        var line = _lyricLines[index];
        var started = Lyrics.WordsStarted(line, time);
        if (started == _litWords) return;
        var block = _lyricBlocks[index];
        if (_litWords < 0)
        {
            block.Text = "";
            foreach (var word in line.Words!) block.Inlines.Add(new System.Windows.Documents.Run(word.Text) { Foreground = DimWord });
        }
        _litWords = started;
        var runs = block.Inlines.OfType<System.Windows.Documents.Run>().ToList();
        for (var i = 0; i < runs.Count; i++) runs[i].Foreground = i < started ? LitWord : DimWord;
    }

    private void CenterLine(int index, bool animate)
    {
        if (_lyricsHost is null || _lyricsList is null || index < 0 || index >= _lyricBlocks.Count || _lyricsHost.ActualHeight <= 0) return;
        _lyricsList.UpdateLayout();
        var block = _lyricBlocks[index];
        var top = block.TranslatePoint(new Point(0, 0), _lyricsList).Y;
        var maximum = Math.Max(0, _lyricsList.ActualHeight - _lyricsHost.ActualHeight);
        var target = -Math.Clamp(top + block.ActualHeight / 2 - _lyricsHost.ActualHeight * 0.42, 0, maximum);
        if (!animate)
        {
            _lyricShift.BeginAnimation(TranslateTransform.YProperty, null);
            _lyricShift.Y = target;
            return;
        }
        _lyricShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(520))
        { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
    }

    /// <summary>The line on the card's front: the old one slips up and fades, the new one rises in.</summary>
    private void ShowCardLine(string text, bool animate)
    {
        if (_cardLine is null || _cardLine.Text == text) return;
        var shift = (TranslateTransform)_cardLine.RenderTransform;
        void Set()
        {
            _cardLine.Text = text;
            if (!animate) return;
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(9, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            _cardLine.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        }
        if (!animate || _cardLine.Text.Length == 0) { Set(); return; }
        var leave = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
        leave.Completed += (_, _) => Set();
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, TimeSpan.FromMilliseconds(110)));
        _cardLine.BeginAnimation(UIElement.OpacityProperty, leave);
    }
}
