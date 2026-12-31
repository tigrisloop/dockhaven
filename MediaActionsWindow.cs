using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using Dockhaven.Files;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// Quick actions on one picture or video: resize, convert, compress, drop the photo details, trim. The result is a new file next
/// to the original; the original changes only when "replace" is ticked. Closing the window cancels the job.
/// </summary>
internal sealed class MediaActionsWindow : Window
{
    private readonly string _path;
    private readonly bool _video;
    private readonly Func<string, Task<bool>> _recycle;
    private readonly TextBlock _info = new();
    private readonly Grid _form = new();
    private readonly ProgressBar _progress = new() { Height = 6, Margin = new(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    private CancellationTokenSource? _job;
    private TimeSpan _duration;
    private nint _handle;
    private bool _ready, _frames;

    internal ComboBox Format { get; } = new();
    internal ComboBox Size { get; } = new();
    internal ComboBox Quality { get; } = new();
    internal TextBox TrimStart { get; } = new();
    internal TextBox TrimEnd { get; } = new();
    internal CheckBox Replace { get; } = new() { Margin = new(0, 10, 0, 0) };
    internal TextBlock Note { get; } = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 10, 0, 0) };
    internal TextBlock Status { get; } = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 10, 0, 0) };
    internal Button Start { get; }
    internal Button Stop { get; }
    /// <summary>The last read or job.</summary>
    internal Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>The one way in. On the app's own thread: the Quick Look thread ends when Quick Look is switched off.</summary>
    internal static void Open(string path) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        var window = new MediaActionsWindow(path);
        window.Loaded += (_, _) => window.Pending = window.Load();
        window.Show();
        window.Activate();
    });

    internal MediaActionsWindow(string path, Func<string, Task<bool>>? recycle = null)
    {
        _path = path;
        _video = FileKinds.Of(path) == FileKind.Video;
        _recycle = recycle ?? Recycle;
        Title = UiText.Get("MediaTitle") + " — " + Path.GetFileName(path);
        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        SetBinding(FlowDirectionProperty, new Binding(nameof(UiText.FlowDirection)) { Source = UiText.Current });
        Language = UiText.ContentLanguage;

        var heading = new TextBlock { Text = Path.GetFileName(path), FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = path };
        _info.SetResourceReference(ForegroundProperty, "TextSecondary");
        // Numbers stay in their order in Arabic too; "Left" is then the right, where the line starts.
        _info.FlowDirection = System.Windows.FlowDirection.LeftToRight;
        _info.HorizontalAlignment = HorizontalAlignment.Left;
        Note.SetResourceReference(ForegroundProperty, "TextSecondary");
        _form.Margin = new(0, 8, 0, 0);
        _form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Row("MediaFormat", Format);
        Row("MediaSize", Size);
        if (_video)
        {
            Row("MediaTrimStart", TrimStart);
            Row("MediaTrimEnd", TrimEnd);
        }
        else
        {
            var label = Row("MediaQuality", Quality);
            Format.SelectionChanged += (_, _) =>
            {
                label.Visibility = Quality.Visibility = Chosen<ImageFormat>(Format) is { Lossy: true } ? Visibility.Visible : Visibility.Collapsed;
                ShowNote();
            };
        }
        Choices();

        var replace = UiText.Get("MediaReplace");
        Replace.Content = new TextBlock { Text = replace, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(Replace, replace);
        ShowNote();

        Start = Make("MediaStart", () => Pending = Run());
        Stop = Make("MediaCancel", () => _job?.CancelAsync());
        Stop.Visibility = Visibility.Collapsed;
        Start.IsDefault = true;
        Start.IsEnabled = false;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 14, 0, 0) };
        buttons.Children.Add(Stop);
        buttons.Children.Add(Start);

        var root = new StackPanel { Margin = new(18) };
        foreach (var part in new UIElement[] { heading, _info, _form, Replace, Note, _progress, Status, buttons }) root.Children.Add(part);
        Content = root;

        Closed += (_, _) => _job?.CancelAsync();
        PreviewKeyDown += (_, e) =>
        {
            // A held Enter (the one that opened this window from the preview) must not press Save.
            if (e.Key == Key.Enter && e.IsRepeat) { e.Handled = true; return; }
            if (e.Key != Key.Escape || Format.IsDropDownOpen || Size.IsDropDownOpen || Quality.IsDropDownOpen) return;
            e.Handled = true;
            if (_job is { } job) job.CancelAsync();
            else Close();
        };
    }

    // The handle is taken before the job starts: the job must never wait for this window's thread.
    private Task<bool> Recycle(string path) => FileOperations.DeleteAsync([path], permanently: false, _handle, alone: true);

    private void ShowNote()
    {
        var lines = new List<string> { UiText.Get(_video ? "MediaTrimHint" : "MediaNoDetails") };
        if (Chosen<ImageFormat>(Format) is { SeeThrough: false }) lines.Add(UiText.Get("MediaOnWhite"));
        if (_frames) lines.Add(UiText.Get("MediaSeveralFrames"));
        Note.Text = string.Join(Environment.NewLine, lines);
    }

    private Button Make(string key, Action click)
    {
        var button = new Button { Content = UiText.Get(key), Padding = new(18, 7, 18, 7), Margin = new(8, 0, 0, 0) };
        AutomationProperties.SetName(button, UiText.Get(key));
        button.SetResourceReference(StyleProperty, "SettingsButton");
        button.Click += (_, _) => click();
        return button;
    }

    private TextBlock Row(string key, Control control)
    {
        var label = new TextBlock { Text = UiText.Get(key), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 6, 12, 0) };
        control.Margin = new(0, 6, 0, 0);
        AutomationProperties.SetName(control, label.Text);
        AutomationProperties.SetLabeledBy(control, label);
        _form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(label, _form.RowDefinitions.Count - 1);
        Grid.SetRow(control, _form.RowDefinitions.Count - 1);
        Grid.SetColumn(control, 1);
        _form.Children.Add(label);
        _form.Children.Add(control);
        return label;
    }

    private static void Add(ComboBox box, string text, object value) => box.Items.Add(new ComboBoxItem { Content = text, Tag = value });

    private static T? Chosen<T>(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag is T value ? value : default;

    /// <summary>Fills the lists. The kind of the file itself is chosen at first, where Windows can write it.</summary>
    private void Choices()
    {
        var own = Path.GetExtension(_path);
        Add(Size, UiText.Get("MediaSizeSame"), _video ? 0 : (100, 0));
        if (_video)
        {
            foreach (var format in VideoActions.Formats) Add(Format, format.Name, format);
            foreach (var limit in new[] { 1080, 720, 480 }) Add(Size, limit + "p", limit);
            Format.SelectedIndex = Math.Max(0, VideoActions.Formats.ToList().FindIndex(format => format.Extension.Equals(own, StringComparison.OrdinalIgnoreCase)));
        }
        else
        {
            var formats = ImageActions.Formats();
            foreach (var format in formats) Add(Format, format.Name, format);
            foreach (var percent in new[] { 75, 50, 25 }) Add(Size, percent + " %", (percent, 0));
            foreach (var side in new[] { 3840, 1920, 1280, 800 }) Add(Size, string.Format(UiText.Get("MediaSizeLongest"), side), (100, side));
            Add(Quality, UiText.Get("MediaQualityHigh"), 0.92);
            Add(Quality, UiText.Get("MediaQualityMedium"), 0.75);
            Add(Quality, UiText.Get("MediaQualityLow"), 0.55);
            Quality.SelectedIndex = 0;
            Format.SelectedIndex = Math.Max(0, formats.ToList().FindIndex(format => format.Extensions.Contains(own, StringComparer.OrdinalIgnoreCase)));
        }
        Size.SelectedIndex = 0;
    }

    /// <summary>Reads the size of the file, off the window's thread. Only then can something be saved.</summary>
    internal async Task Load()
    {
        try
        {
            if (_video)
            {
                var video = await Task.Run(() => VideoActions.Info(_path));
                _duration = video.Duration;
                var length = video.Duration.ToString(video.Duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
                _info.Text = $"{video.Width} × {video.Height} · {length}";
            }
            else
            {
                var picture = await Task.Run(() => ImageActions.Info(_path));
                _info.Text = $"{picture.Width} × {picture.Height}";
                if (picture.Frames > 1)
                {
                    Replace.IsEnabled = false;
                    _frames = true;
                    ShowNote();
                }
            }
            _ready = Start.IsEnabled = true;
            Format.Focus();
        }
        catch (MediaActionException ex) { Say(UiText.Get(ex.Key)); }
    }

    private async Task Run()
    {
        if (!_ready || _job is not null) return;
        var replace = Replace.IsChecked == true;
        var progress = new Progress<double>(value => _progress.Value = value);
        Func<CancellationToken, Task<string>> save;
        if (_video)
        {
            if (VideoActions.Range(TrimStart.Text, TrimEnd.Text, _duration) is not { } range)
            {
                Say(UiText.Get("MediaBadTrim"));
                TrimStart.Focus();
                return;
            }
            var options = new VideoOptions(Chosen<VideoFormat>(Format)!, Chosen<int>(Size), range.Start,
                string.IsNullOrWhiteSpace(TrimEnd.Text) ? null : range.End, replace);
            save = token => VideoActions.Save(_path, options, progress, _recycle, token);
        }
        else
        {
            var (percent, longest) = Chosen<(int, int)>(Size);
            var options = new ImageOptions(Chosen<ImageFormat>(Format)!, percent, longest, Chosen<double>(Quality), replace);
            save = token => ImageActions.Save(_path, options, _recycle, token);
        }

        _handle = new WindowInteropHelper(this).Handle;
        using var job = _job = new CancellationTokenSource();
        Busy(true);
        Say(UiText.Get("MediaWorking"));
        try
        {
            var made = await Task.Run(() => save(job.Token));
            Say(string.Format(UiText.Get("MediaDone"), Path.GetFileName(made)));
            if (replace) _ready = false; // the file this window was opened for is in the Recycle Bin
        }
        catch (OperationCanceledException) { Say(UiText.Get("MediaCanceled")); }
        catch (MediaActionException ex) { Say(UiText.Get(ex.Key)); }
        // Anything else (a full disk, no right to write here) must not take the dock down.
        catch (Exception ex)
        {
            AppLog.Write("Quick actions: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8"));
            Say(UiText.Get("MediaFailed"));
        }
        finally
        {
            _job = null;
            Busy(false);
        }
    }

    private void Busy(bool busy)
    {
        _form.IsEnabled = !busy;
        Replace.Visibility = busy ? Visibility.Hidden : Visibility.Visible;
        Start.IsEnabled = !busy && _ready;
        Stop.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _progress.IsIndeterminate = busy && !_video;
        _progress.Value = 0;
    }

    private void Say(string text)
    {
        Status.Text = text;
        ScreenReader.Announce(Status, text, polite: true);
    }
}
