using System.Runtime.InteropServices;
using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// Clipboard history: remembers the last copied texts (this session only, never written to disk), pin the ones you
/// keep reusing, click one to copy it again. Copies an app marks as private (password managers do) are skipped.
/// The list itself is <see cref="ClipboardHistory"/>, which Quick Search shows too; only this widget records into it.
/// </summary>
public sealed class ClipboardWidget : DockWidget
{
    private const int MaxLength = 20000;

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();

    private readonly ClipboardHistory _history;
    private readonly Button _tile;
    private readonly WidgetPopup _popup;
    private readonly TextBlock _first;
    private readonly TextBlock _caption;
    private readonly StackPanel _list = new();
    private readonly StackPanel _card = new();
    private readonly TextBox _filter = new();
    private readonly Func<Action, IDisposable> _listen;
    private IDisposable? _listening; // only while the widget is on
    private uint _sequence;

    public ClipboardWidget() : this(changed => new ClipboardListener(changed)) { }

    /// <summary>The source of "the clipboard changed" is given, so a test need not listen to the real one.</summary>
    internal ClipboardWidget(Func<Action, IDisposable> listen, ClipboardHistory? history = null)
    {
        _listen = listen;
        _history = history ?? ClipboardHistory.Shared;
        var icon = Ui.Icon("IconClipboard", 15);
        icon.Margin = new Thickness(0, 0, 9, 0);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _first = Ui.Text("", 12, FontWeights.SemiBold);
        _first.MaxWidth = 140;
        _caption = Ui.Text("", 10, brushKey: "TextSecondary");
        text.Children.Add(_first);
        text.Children.Add(_caption);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(icon);
        row.Children.Add(text);
        _tile = Ui.Tile(row, (_, _) => Toggle());
        _popup = new WidgetPopup(_tile);

        var clear = Ui.IconButton(Ui.Icon("IconTrash", 12), (_, _) =>
        {
            _history.ClearUnpinned();
        }, UiText.Get("ClipClear"));
        _card.Children.Add(Ui.Header(UiText.Get("ClipTitle"), () => _popup.Close(), clear));
        var app = (App)Application.Current;
        _filter.ToolTip = app.T("Filter clipboard history", "تصفية سجل الحافظة");
        System.Windows.Automation.AutomationProperties.SetName(_filter, (string)_filter.ToolTip);
        _filter.TextChanged += (_, _) => Render();
        _card.Children.Add(_filter);
        var exclusions = new TextBox { Text = app.Prefs.ClipboardExcludedApps, Margin = new Thickness(0, 4, 0, 0) };
        var exclusionLabel = app.T("Exclude apps (EXE names separated by commas)", "استبعاد التطبيقات (أسماء EXE مفصولة بفواصل)");
        exclusions.ToolTip = exclusionLabel;
        System.Windows.Automation.AutomationProperties.SetName(exclusions, exclusionLabel);
        _card.Children.Add(Ui.Text(exclusionLabel, 11));
        _card.Children.Add(exclusions);
        var apply = new Button { Content = app.T("Save exclusions and clear history", "حفظ الاستثناءات ومسح السجل") };
        apply.Click += (_, _) =>
        {
            app.Change(() => app.Prefs.ClipboardExcludedApps = exclusions.Text.Trim());
            _history.Clear();
        };
        _card.Children.Add(apply);
        _list.Margin = new Thickness(0, 2, 0, 0);
        _card.Children.Add(Ui.FadingScroller(_list, 340));
        UiText.Current.PropertyChanged += OnLanguageChanged;
        _history.Changed += Render;
        Render();
    }

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Render();

    public override void Dispose()
    {
        UiText.Current.PropertyChanged -= OnLanguageChanged; // the language object outlives every widget
        _history.Changed -= Render;                          // and so does the list of copies
        base.Dispose();
    }

    public override string Id => WidgetIds.Clipboard;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _popup.IsOpen;
    public override void ClosePopup() => _popup.Close();

    public override void Start()
    {
        if (_listening is not null) return;
        _sequence = GetClipboardSequenceNumber(); // what was copied while the widget was off stays out
        _listening = _listen(Read);
        _history.Recording = true;
    }

    public override void Stop()
    {
        if (_listening is not null) _history.Recording = false;
        _listening?.Dispose();
        _listening = null;
        _popup.Close();
    }

    // SetLive is not overridden on purpose: copies made while the dock or top bar is hidden belong in the history too.

    private void Read()
    {
        var sequence = GetClipboardSequenceNumber();
        if (sequence == _sequence || sequence == _history.OwnSequence) return; // our own copy of a clip is not a new one
        _sequence = sequence;
        if (SelectionGrab.OwnsClipboard(sequence)) return; // reading a selection copies and puts back: neither is the person's copy
        try
        {
            if (Clipboard.GetDataObject() is not { } content || IsPrivate(content) || ExcludedOwner()) return;
            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText();
                if (GetClipboardSequenceNumber() != sequence) return; // replaced since the check: its own notice checks and reads the new content
                if (!string.IsNullOrWhiteSpace(text) && text.Length <= MaxLength) _history.Add(new ClipboardClip(text));
                return;
            }
            if (!_history.RoomForImage(0) || !Clipboard.ContainsImage()
                || Clipboard.GetImage() is not { PixelWidth: > 0, PixelHeight: > 0 } bitmap) return;
            if (GetClipboardSequenceNumber() != sequence) return;
            if (!_history.RoomForImage((long)bitmap.PixelWidth * bitmap.PixelHeight * 4)) return;
            var pixels = new FormatConvertedBitmap(bitmap, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var stride = pixels.PixelWidth * 4;
            var data = new byte[stride * pixels.PixelHeight];
            pixels.CopyPixels(data, stride, 0);
            var snapshot = BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96, pixels.Format, null, data, stride);
            snapshot.Freeze();
            _history.Add(new ClipboardClip(((App)Application.Current).T("Image", "صورة") + $" · {snapshot.PixelWidth} × {snapshot.PixelHeight}", snapshot));
        }
        catch (ExternalException)
        {
            // Another app holds the clipboard right now; the next copy is caught normally.
        }
    }

    /// <summary>
    /// The two marks Windows documents for content a history must leave alone. The monitor mark counts by being there;
    /// the history mark holds a number and only 1 allows the copy. A mark that cannot be read counts as private.
    /// </summary>
    internal static bool IsPrivate(IDataObject data)
    {
        const string history = "CanIncludeInClipboardHistory";
        try
        {
            if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false)) return true;
            if (!data.GetDataPresent(history, false)) return false;
            return data.GetData(history, false) is not MemoryStream value || value.Length < 4 || BitConverter.ToInt32(value.ToArray()) != 1;
        }
        catch (Exception) { return true; } // whatever went wrong, the answer is unknown
    }

    private static bool ExcludedOwner()
    {
        var names = ((App)Application.Current).Prefs.ClipboardExcludedApps
            .Split([',', '،'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length == 0) return false;
        WindowPlacement.GetWindowThreadProcessId(GetClipboardOwner(), out var pid);
        if (pid == 0) return true;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return names.Any(name => string.Equals(System.IO.Path.GetFileNameWithoutExtension(name), process.ProcessName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return true; }
    }

    internal static string OneLine(string text)
    {
        var line = string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return line.Length > 90 ? line[..90] + "…" : line;
    }

    private void Render()
    {
        var clips = _history.Clips;
        _first.Text = clips.Count > 0 ? OneLine(clips[0].Text) : UiText.Get("ClipTitle");
        _caption.Text = clips.Count > 0 ? UiText.Format("ClipCount", clips.Count) : UiText.Get("ClipEmptyShort");
        _list.Children.Clear();
        if (clips.Count == 0)
        {
            var empty = Ui.Text(UiText.Get("ClipEmpty"), 11.5, brushKey: "TextSecondary");
            empty.TextWrapping = TextWrapping.Wrap;
            _list.Children.Add(empty);
            return;
        }
        foreach (var clip in _history.Find(_filter.Text)) _list.Children.Add(Row(clip));
    }

    private FrameworkElement Row(ClipboardClip clip)
    {
        var text = Ui.Text(OneLine(clip.Text), 12, clip.Pinned ? FontWeights.SemiBold : FontWeights.Normal);
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxHeight = 34;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.VerticalAlignment = VerticalAlignment.Center;
        var pin = Ui.IconButton(Ui.Icon(clip.Pinned ? "IconUnpin" : "IconPin", 11, brushKey: clip.Pinned ? "TextPrimary" : "TextSecondary"), (_, e) =>
        {
            e.Handled = true;
            _history.TogglePin(clip);
        }, UiText.Get(clip.Pinned ? "ClipUnpin" : "ClipPin"), 26, 26);
        var remove = Ui.IconButton(Ui.Icon("IconClose", 10, brushKey: "TextSecondary"), (_, e) =>
        {
            e.Handled = true;
            _history.Remove(clip);
        }, UiText.Get("ClipRemove"), 26, 26);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(pin);
        buttons.Children.Add(remove);
        DockPanel.SetDock(buttons, Dock.Right);
        var row = new DockPanel { LastChildFill = true };
        row.Children.Add(buttons);
        if (clip.Image is not null)
        {
            var app = (App)Application.Current;
            var ocr = new Button { Content = "OCR", ToolTip = app.T("Copy text from image", "نسخ النص من الصورة") };
            System.Windows.Automation.AutomationProperties.SetName(ocr, (string)ocr.ToolTip);
            ocr.Click += (_, e) =>
            {
                e.Handled = true;
                var menu = new ContextMenu { PlacementTarget = ocr, FlowDirection = app.Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
                foreach (var language in Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages)
                {
                    var choice = new MenuItem { Header = language.DisplayName };
                    choice.Click += async (_, _) =>
                    {
                        try
                        {
                            var value = await ClipboardOcr.Read(clip.Image, language);
                            if (string.IsNullOrWhiteSpace(value)) { Ui.ShowHud("IconClipboard", app.T("No text found", "لم يتم العثور على نص")); return; }
                            Clipboard.SetText(value);
                            Ui.ShowHud("IconCheck", UiText.Get("ClipCopiedHud"));
                        }
                        catch (Exception ex) when (ex is ExternalException or ArgumentException or InvalidOperationException)
                        { Ui.ShowHud("IconClipboard", app.T("Could not copy text", "تعذّر نسخ النص")); }
                    };
                    menu.Items.Add(choice);
                }
                if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = app.T("Install an OCR language in Windows Settings", "ثبّت لغة للتعرف على النص في إعدادات ويندوز"), IsEnabled = false });
                menu.IsOpen = true;
            };
            buttons.Children.Insert(0, ocr);
            var thumbnail = new Image { Source = clip.Image, Width = 44, Height = 34, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(thumbnail, Dock.Left);
            row.Children.Add(thumbnail);
        }
        row.Children.Add(text);
        var button = Ui.Tile(row, (_, _) => CopyBack(clip), 8);
        button.Height = double.NaN;
        button.MinHeight = 34;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 1, 0, 1);
        button.ToolTip = clip.Text.Length > 400 ? clip.Text[..400] + "…" : clip.Text;
        return button;
    }

    private void CopyBack(ClipboardClip clip)
    {
        if (!_history.Copy(clip)) return; // clipboard busy: the card stays open so the click can be repeated
        Ui.ShowHud("IconCheck", UiText.Get("ClipCopiedHud"));
        _popup.Close();
    }

    private void Toggle()
    {
        if (!_popup.IsOpen) _popup.SetContent(_card, 340);
        _popup.Toggle();
    }
}
