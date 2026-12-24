using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Voice memo: one click starts recording from the default microphone, the next saves it (.m4a through Windows, .wav when
/// Windows has no encoder). While recording the tile shows a red dot, the time and the microphone level; the card pauses,
/// resumes and finishes, lists the latest recordings (click to play; rename; move to the Recycle Bin) and picks the folder.
/// The timer and level run only during a recording.
/// </summary>
public sealed class VoiceMemoWidget : DockWidget
{
    private static readonly System.Windows.Media.Brush Red = Ui.Solid("#FFFF453A");
    private const double LevelWidth = 64;

    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly ContentControl _icon = new() { Focusable = false, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _title;
    private readonly TextBlock _caption;
    private readonly Border _levelFill = new() { Height = 3, Width = 0, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, Background = Red };
    private readonly Grid _level;
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly VoiceRecorder _recorder = new();
    private MicLevel? _mic;
    private string? _renaming;
    private bool _busy, _blocked, _stoppedWhileStarting, _pulsing, _closing;

    public VoiceMemoWidget()
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _title = Ui.Text("", 12, FontWeights.SemiBold);
        _title.FontFeatures();
        _caption = Ui.Text("", 10, brushKey: "TextSecondary");
        _level = new Grid { Width = LevelWidth, Height = 10, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        _level.Children.Add(new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = Ui.Solid("#33FFFFFF") });
        _level.Children.Add(_levelFill);
        text.Children.Add(_title);
        text.Children.Add(_caption);
        text.Children.Add(_level);
        var record = Ui.IconButton(_icon, (_, e) =>
        {
            e.Handled = true;
            _ = ToggleRecordingAsync();
        }, UiText.Get("MemoRecordStop"), 30, 30);
        _icon.Margin = new Thickness(0);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        record.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(record);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle(), 7);
        _popup = new WidgetPopup(_tile);
        _clock.Tick += (_, _) => Render();
        UiText.Current.PropertyChanged += OnLanguageChanged;
        Render();
    }

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The language object is shared by every thread; only the thread that owns this widget may touch it.
        if (_tile.Dispatcher.CheckAccess()) Render();
    }

    public override void Dispose()
    {
        _closing = true;
        UiText.Current.PropertyChanged -= OnLanguageChanged; // the language object outlives every widget
        base.Dispose();
        _recorder.SaveOnExit(VoiceRecorder.ExitLimit); // the program may end right after this
    }

    public override string Id => WidgetIds.VoiceMemo;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start() { }

    public override void Stop()
    {
        // Hidden while recording: keep what was said. Hidden while the microphone is still starting: BeginAsync stops it as soon as it is on.
        if (_recorder.Active) _ = FinishAsync();
        else if (_busy) _stoppedWhileStarting = true;
        _popup.Close();
    }

    /// <summary>The chosen folder, or Documents\Ses Kayıtları. A folder from an imported settings file must be a full local path (no network share, no relative path).</summary>
    private string Folder => ResolveFolder(Current.MemoFolder);

    /// <summary>The chosen folder when it is a full local path (not a network share in any spelling, not a device path, not relative), else Documents\Ses Kayıtları.</summary>
    internal static string ResolveFolder(string? chosen) => ShortcutPolicy.IsLocalFullPath(chosen) && chosen!.Length <= 260
        ? chosen
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Ses Kayıtları");

    /// <summary>A recording that began after the widget was hidden must be saved and stopped at once: nothing on screen would show the microphone is on.</summary>
    internal static bool StopAtOnce(bool stoppedWhileStarting, RecordStart result) => stoppedWhileStarting && result == RecordStart.Started;

    private async Task ToggleRecordingAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (_recorder.Active) await FinishAsync();
            else await BeginAsync();
        }
        finally { _busy = false; }
    }

    private async Task BeginAsync()
    {
        _blocked = false;
        _stoppedWhileStarting = false;
        RecordStart result;
        try { result = await _recorder.StartAsync(Folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            AppLog.Write("Voice memo folder: " + ex.Message);
            result = RecordStart.Failed;
        }
        if (result != RecordStart.Started)
        {
            _blocked = result == RecordStart.MicDenied;
            Ui.ShowHud("IconMic", UiText.Get(_blocked ? "MemoMicBlocked" : "MemoNoMic"));
            Render();
            if (_blocked) Open(); // the card has the button to Windows' microphone settings
            return;
        }
        if (StopAtOnce(_stoppedWhileStarting, result))
        {
            _stoppedWhileStarting = false;
            await FinishAsync();
            return;
        }
        _mic = new MicLevel();
        _clock.Start();
        Render();
        if (_popup.IsOpen) Build();
    }

    private async Task FinishAsync()
    {
        _clock.Stop();
        var elapsed = _recorder.Clock.Elapsed(DateTime.Now);
        var saved = await _recorder.StopAsync();
        _mic?.Dispose();
        _mic = null;
        if (_closing) return; // the dock is going: nothing left to show
        if (saved is not null) Ui.ShowHud("IconMic", UiText.Format("MemoSaved", elapsed.ToString(@"m\:ss")));
        Render();
        if (_popup.IsOpen) Build();
    }

    private async Task PauseResumeAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (_recorder.Paused) await _recorder.ResumeAsync();
            else await _recorder.PauseAsync();
        }
        finally { _busy = false; }
        Render();
        if (_popup.IsOpen) Build();
    }

    private void Render()
    {
        _tile.ToolTip = Folder;
        if (_recorder.Active)
        {
            if (_icon.Content is not System.Windows.Shapes.Rectangle dot)
            {
                dot = new System.Windows.Shapes.Rectangle { Width = 12, Height = 12, RadiusX = 3, RadiusY = 3, Fill = Red };
                _icon.Content = dot;
                _pulsing = false;
            }
            // A slow pulse says the microphone is on; it stops while paused, starts again on resume, and never runs with animations off
            // (the dock window is layered: an endless animation repaints all of it).
            var pulse = !_recorder.Paused && AnimationPolicy.Allowed;
            if (pulse != _pulsing)
            {
                _pulsing = pulse;
                if (pulse)
                {
                    var animation = new DoubleAnimation(1, 0.45, TimeSpan.FromMilliseconds(700)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
                    Timeline.SetDesiredFrameRate(animation, AnimationPolicy.LoopFrameRate);
                    dot.BeginAnimation(UIElement.OpacityProperty, animation);
                }
                else
                {
                    dot.BeginAnimation(UIElement.OpacityProperty, null);
                    dot.Opacity = 1;
                }
            }
            var elapsed = _recorder.Clock.Elapsed(DateTime.Now);
            _title.Text = elapsed.ToString(elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
            _title.Foreground = Red;
            _caption.Text = UiText.Get(_recorder.Paused ? "MemoPaused" : "MemoRecording");
            _level.Visibility = Visibility.Visible;
            _levelFill.Width = _recorder.Paused ? 0 : LevelWidth * Math.Sqrt(_mic?.Peak() ?? 0);
        }
        else
        {
            _pulsing = false;
            _icon.Content = new System.Windows.Shapes.Ellipse { Width = 13, Height = 13, Fill = Red };
            _title.Text = UiText.Get("MemoTitle");
            _title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            _caption.Text = UiText.Get("MemoTapToRecord");
            _level.Visibility = Visibility.Collapsed;
        }
        // The name carries the state, not the seconds: a name that changes every second is read out again and again.
        System.Windows.Automation.AutomationProperties.SetName(_tile, _recorder.Active ? $"{UiText.Get("MemoTitle")}, {_caption.Text}" : UiText.Get("MemoTitle"));
    }

    private void Toggle()
    {
        if (_popup.IsOpen)
        {
            _popup.Close();
            return;
        }
        Open();
    }

    private void Open()
    {
        Build();
        if (!_popup.IsOpen) _popup.Toggle();
    }

    private void Build()
    {
        var root = new StackPanel();
        var folder = Ui.IconButton(Ui.Icon("IconFolderOpen", 13), (_, _) =>
        {
            try { Directory.CreateDirectory(Folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return; }
            Ui.Open(Folder);
        }, UiText.Get("MemoOpenFolder"));
        var choose = Ui.IconButton(Ui.Icon("IconFolder", 13), (_, e) => ChooseFolder(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)), UiText.Get("MemoChooseFolder") + " · Shift: " + UiText.Get("MemoFolderReset"));
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        tools.Children.Add(choose);
        tools.Children.Add(folder);
        root.Children.Add(Ui.Header(UiText.Get("MemoTitle"), () => _popup.Close(), tools));
        if (_blocked)
        {
            var blocked = Ui.Text(UiText.Get("MemoMicBlocked"), 11.5, brushKey: "TextSecondary");
            blocked.TextWrapping = TextWrapping.Wrap;
            root.Children.Add(blocked);
            var settings = Ui.Pill(UiText.Get("MemoOpenPrivacy"), (_, _) => Ui.Open("ms-settings:privacy-microphone"), "IconMic");
            settings.Margin = new Thickness(0, 6, 0, 8);
            settings.HorizontalAlignment = HorizontalAlignment.Left;
            root.Children.Add(settings);
        }
        if (_recorder.Active)
        {
            var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var pause = Ui.Pill(UiText.Get(_recorder.Paused ? "MemoResume" : "MemoPause"), (_, _) => _ = PauseResumeAsync(), _recorder.Paused ? "GlyphPlay" : "GlyphPause");
            pause.Margin = new Thickness(0, 0, 6, 0);
            controls.Children.Add(pause);
            controls.Children.Add(Ui.Pill(UiText.Get("MemoStop"), (_, _) => _ = ToggleRecordingAsync()));
            root.Children.Add(controls);
        }
        var files = Recordings(Folder);
        if (files.Count == 0)
        {
            var none = Ui.Text(UiText.Get("MemoNone"), 11.5, brushKey: "TextSecondary");
            none.TextWrapping = TextWrapping.Wrap;
            root.Children.Add(none);
        }
        foreach (var file in files) root.Children.Add(Row(file));
        _popup.SetContent(root, 340);
    }

    /// <summary>The latest recordings in the folder. A folder that is gone, unreadable or not a valid path (an imported setting) shows an empty list instead of throwing.</summary>
    private static List<FileInfo> Recordings(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? new DirectoryInfo(folder).EnumerateFiles().Where(f => f.Extension.ToLowerInvariant() is ".m4a" or ".wav").OrderByDescending(f => f.CreationTime).Take(6).ToList()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AppLog.Write("Voice memo list: " + ex.Message);
            return [];
        }
    }

    private FrameworkElement Row(FileInfo file)
    {
        var path = file.FullName;
        var row = new DockPanel { LastChildFill = true };
        var delete = Ui.IconButton(Ui.Icon("IconTrash", 12), (_, e) =>
        {
            e.Handled = true;
            _ = DeleteAsync(path);
        }, UiText.Get("MemoDelete"), 24, 22);
        var rename = Ui.IconButton(Ui.Icon("IconEdit", 12), (_, e) =>
        {
            e.Handled = true;
            _renaming = path;
            Build();
        }, UiText.Get("MemoRename"), 24, 22);
        DockPanel.SetDock(delete, Dock.Right);
        DockPanel.SetDock(rename, Dock.Right);
        var shortName = Path.GetFileNameWithoutExtension(file.Name);
        System.Windows.Automation.AutomationProperties.SetName(delete, UiText.Get("MemoDelete") + ": " + shortName);
        System.Windows.Automation.AutomationProperties.SetName(rename, UiText.Get("MemoRename") + ": " + shortName);
        row.Children.Add(delete);
        row.Children.Add(rename);
        if (_renaming == path)
        {
            var box = new TextBox { Text = Path.GetFileNameWithoutExtension(file.Name), Margin = new Thickness(0, 2, 6, 2), VerticalContentAlignment = VerticalAlignment.Center };
            box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) Rename(path, box.Text);
                else if (e.Key != Key.Escape) return;
                else
                {
                    _renaming = null;
                    Build();
                }
                e.Handled = true;
            };
            row.Children.Add(box);
            return row;
        }
        // The open button holds the file's own name and size only; Rename and Delete are its siblings, not buttons inside a button.
        var inner = new DockPanel();
        var play = Ui.Glyph("GlyphPlay", 10);
        play.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(play, Dock.Left);
        var size = Ui.Text($"{file.Length / 1024.0 / 1024.0:0.0} MB", 10.5, brushKey: "TextSecondary");
        size.Margin = new Thickness(6, 0, 6, 0);
        DockPanel.SetDock(size, Dock.Right);
        inner.Children.Add(play);
        inner.Children.Add(size);
        inner.Children.Add(Ui.Text(shortName, 12, path == _recorder.LastPath ? FontWeights.SemiBold : FontWeights.Normal));
        var open = new Button { Content = inner, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(6, 3, 2, 3) };
        open.SetResourceReference(FrameworkElement.StyleProperty, "WidgetIconButton");
        open.Width = double.NaN;
        open.Height = double.NaN;
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.Click += (_, _) => Ui.Open(path);
        System.Windows.Automation.AutomationProperties.SetName(open, shortName + ", " + size.Text);
        row.Children.Add(open);
        return row;
    }

    private void Rename(string path, string typed)
    {
        _renaming = null;
        var name = VoiceRecorder.SafeName(typed, Path.GetExtension(path));
        try
        {
            if (name is not null && !string.Equals(name, Path.GetFileName(path), StringComparison.Ordinal))
            {
                var target = Path.Combine(Path.GetDirectoryName(path)!, name);
                if (File.Exists(target)) throw new IOException("exists");
                File.Move(path, target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Ui.ShowHud("IconEdit", UiText.Get("MemoRenameFailed"));
        }
        Build();
    }

    private async Task DeleteAsync(string path)
    {
        await Files.FileOperations.DeleteAsync([path], permanently: false, 0);
        if (_popup.IsOpen) Build();
    }

    private void ChooseFolder(bool reset)
    {
        if (reset)
        {
            UpdateSettings(s => s with { MemoFolder = null });
            Build();
            return;
        }
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = UiText.Get("MemoChooseFolder"), InitialDirectory = Directory.Exists(Folder) ? Folder : null };
        if (dialog.ShowDialog() != true) return;
        UpdateSettings(s => s with { MemoFolder = dialog.FolderName });
        Build();
    }
}
