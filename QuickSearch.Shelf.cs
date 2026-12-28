using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>Quick Search's shelf (pins and recent searches under an empty box), its four views and dragging a file out.</summary>
public sealed partial class QuickSearchWindow
{
    private enum QuickSearchView { All, Apps, Files, Actions, Clipboard }

    private const string PinId = "pin:";
    private const string ClearRecentId = "recent-clear";

    private Func<QuickSearchShelfSettings> _shelf = () => ((App)Application.Current).FeaturePreferences.Current.QuickSearchShelf ?? new();
    private Action<QuickSearchShelfSettings> _saveShelf = changed =>
    {
        var preferences = ((App)Application.Current).FeaturePreferences;
        if (preferences.Save(preferences.Current with { QuickSearchShelf = changed }) is { } error) Ui.ShowHud("IconPin", UiText.LocalizeError(error));
    };
    private QuickSearchHistory _history = QuickSearchHistory.Shared;
    private ClipboardHistory _clipboard = ClipboardHistory.Shared;
    private Action<string> _launchApp = target => new InstalledApp("", target[InstalledApp.ShellPrefix.Length..]).Launch();
    private Action<DependencyObject, IDataObject, DragDropEffects, Action> _drag = StartDrag;
    private bool _dragging;
    private QuickSearchView _view;
    private readonly List<ToggleButton> _tabs = [];

    // The drop target takes the focus on the way; that must not close the window in the middle of the drag.
    protected override bool KeepOpenWhenDeactivated => _dragging;

    private FrameworkElement ViewTabs()
    {
        var tabs = new WrapPanel { Margin = new Thickness(15, 0, 15, 8) };
        foreach (var view in new[] { QuickSearchView.Apps, QuickSearchView.Files, QuickSearchView.Actions, QuickSearchView.Clipboard })
        {
            var name = UiText.Get("QuickSearchShelf" + view);
            var keys = "Ctrl+" + (int)view;
            var tab = new ToggleButton { Content = name, ToolTip = keys, Tag = view };
            tab.SetResourceReference(StyleProperty, "WidgetProfileTab");
            AutomationProperties.SetName(tab, name);
            AutomationProperties.SetAcceleratorKey(tab, keys);
            tab.Click += (_, _) =>
            {
                SetView(view);
                _box.Focus();
            };
            _tabs.Add(tab);
            tabs.Children.Add(tab);
        }
        return tabs;
    }

    /// <summary>Shows one kind of result only; the same view again shows everything.</summary>
    private void SetView(QuickSearchView view)
    {
        _view = _view == view ? QuickSearchView.All : view;
        foreach (var tab in _tabs) tab.IsChecked = (QuickSearchView)tab.Tag == _view;
        if (_strip is not null) _strip.Visibility = StripShows ? Visibility.Visible : Visibility.Collapsed;
        _held.Clear();
        _chosenResult = null;
        _shownFor = "\0"; // the rows on screen answer the other view: a key pressed now waits for this one
        Query();
    }

    private bool StripShows => _box.Text.Length == 0 && _view != QuickSearchView.Clipboard;

    private QuickSearchEngine ViewEngine() => _view == QuickSearchView.All ? _engine : new QuickSearchEngine([.. _sources.Where(source => _view switch
    {
        QuickSearchView.Apps => source is AppSource,
        QuickSearchView.Files => source.Files,
        _ => source is ActionSource or WindowCommandSource
    })]);

    /// <summary>Alt+1 to Alt+9 open a pin, Ctrl+1 to Ctrl+4 switch the view, Delete on an empty box forgets the recent searches.</summary>
    private bool Shortcut(Key key, Key system, ModifierKeys modifiers, bool repeat)
    {
        // Alt alone: AltGr is Ctrl+Alt and types a character, and Alt with the number pad types a code.
        if (key == Key.System && modifiers == ModifierKeys.Alt && system is >= Key.D1 and <= Key.D9)
        {
            var pin = _box.Text.Length == 0 ? _rows.Where(row => row.Id.StartsWith(PinId, StringComparison.Ordinal)).ElementAtOrDefault(system - Key.D1) : null;
            if (!repeat) pin?.Open();
            return true;
        }
        var view = key switch
        {
            >= Key.D1 and <= Key.D4 => (QuickSearchView)(key - Key.D0),
            >= Key.NumPad1 and <= Key.NumPad4 => (QuickSearchView)(key - Key.NumPad0),
            _ => QuickSearchView.All
        };
        if (modifiers == ModifierKeys.Control && view != QuickSearchView.All)
        {
            if (!repeat) SetView(view);
            return true;
        }
        if (key != Key.Delete || modifiers != ModifierKeys.None || repeat || _box.Text.Length > 0 || !_rows.Any(row => row.Id == ClearRecentId)) return false;
        ClearRecent();
        return true;
    }

    /// <summary>What stands under the empty box: the pins with their keys, then the recent searches.</summary>
    private void ShowShelf()
    {
        var rows = _shelf().Clean().Pins.Select(PinRow).ToList();
        var recent = _history.Recent();
        rows.AddRange(recent.Select(RecentRow));
        if (recent.Count > 0) rows.Add(new(ClearRecentId, UiText.Get("QuickSearchShelfClear"), "Delete", () => Ui.Icon("IconTrash", 18), ClearRecent));
        foreach (var row in rows) row.Build = () => View(row);
        _results = [];
        Put("", rows, [.. rows]);
    }

    private Row PinRow(QuickSearchPin pin, int index) => new(PinId + pin.Target, pin.Name, "Alt+" + (index + 1), () => PinPicture(pin.Target), () => OpenPin(pin.Target),
        (UiText.Get("QuickSearchShelfUnpin"), () => Unpin(pin.Target)));

    private Row RecentRow(string query) => new("recent:" + query, query, UiText.Get("QuickSearchShelfRecent"), () => Ui.Icon("IconSearch", 18), () =>
    {
        _box.Text = query;
        _box.CaretIndex = query.Length;
        _box.Focus();
    });

    private void ClearRecent()
    {
        if (!_history.Clear()) Ui.ShowHud("IconTrash", UiText.Get("QuickSearchShelfClearFailed"));
        _chosenResult = null;
        ShowShelf();
    }

    private FrameworkElement PinPicture(string target) =>
        InstalledApp.IsShellTarget(target) ? new Image { Source = NotificationApps.Icon(target[InstalledApp.ShellPrefix.Length..]), Width = 28, Height = 28 }
        : SettingsCatalog.All.FirstOrDefault(item => item.Target.Equals(target, StringComparison.OrdinalIgnoreCase)) is { } page ? Ui.Icon(page.Icon, 18)
        : ShortcutPolicy.IsLocalFullPath(target) ? FilePicture(target, isApp: false)
        : Ui.Icon("IconGlobe", 18);

    private void OpenPin(string target)
    {
        if (!QuickSearchPins.Pinnable(target)) return;
        Dismiss();
        if (InstalledApp.IsShellTarget(target))
        {
            _launchApp(target);
            AppUsage.Record(target[InstalledApp.ShellPrefix.Length..]);
        }
        else
        {
            if (PinOpens(target) is { } opened) _launch(opened);
            AppUsage.Record(QuickSearchActions.IsKnownTarget(target) ? AppUsage.KeyOf(target) : AppUsage.FileKey(target));
        }
    }

    /// <summary>
    /// What a pin's target starts. Windows completes a path that names no file ("probe" runs "probe.bat"), so a file is opened only
    /// when it stands there under this exact name, with an ending; else its folder, closed with "\" for the same reason.
    /// </summary>
    private static string? PinOpens(string target) =>
        !ShortcutPolicy.IsLocalFullPath(target) || QuickSearchActions.IsKnownTarget(target) ? target
        : Directory.Exists(target) ? FileSource.Folder(target)
        : Path.HasExtension(target) && File.Exists(target) ? target
        : FileSource.Folder(Path.GetDirectoryName(target));

    private (string Name, Action Run) ShelfPin(string name, string target) => (UiText.Get("QuickSearchShelfPin"), () => Pin(name, target));

    private void Pin(string name, string target)
    {
        var settings = _shelf().Clean();
        var pins = QuickSearchPins.Add(settings.Pins, name, target);
        if (!ReferenceEquals(pins, settings.Pins)) _saveShelf(settings with { Pins = pins });
        else if (pins.Count >= QuickSearchPins.Max) Ui.ShowHud("IconPin", UiText.Get("QuickSearchShelfFull"));
    }

    private void Unpin(string target)
    {
        var settings = _shelf().Clean();
        _saveShelf(settings with { Pins = QuickSearchPins.Remove(settings.Pins, target) });
    }

    /// <summary>The words of a search go to the history only now that one of its results is opened; never from the clipboard view.</summary>
    private void Remember()
    {
        if (_view != QuickSearchView.Clipboard && _shownFor != "\0") _history.Add(_shownFor);
    }

    private void ShowClipboard(string query)
    {
        var rows = _clipboard.Recording ? _clipboard.Find(query).Select(ClipRow).ToList() : [];
        foreach (var row in rows) row.Build = () => View(row);
        var lines = rows.ToList();
        var note = !_clipboard.Recording ? "QuickSearchShelfClipboardOff" : _clipboard.Clips.Count == 0 ? "ClipEmpty" : null;
        if (note is not null) lines.Add(Note(UiText.Get(note)));
        _results = [];
        Put(query, rows, lines);
    }

    private Row ClipRow(ClipboardClip clip) => new("clip:" + RuntimeHelpers.GetHashCode(clip), ClipboardWidget.OneLine(clip.Text), "",
        () => clip.Image is { } image ? new Image { Source = image, Width = 28, Height = 28 } : Ui.Icon("IconClipboard", 18), () =>
        {
            if (!_clipboard.Copy(clip)) return; // another app holds the clipboard: stay, so Enter can be pressed again
            Dismiss();
            Ui.ShowHud("IconCheck", UiText.Get("ClipCopiedHud"));
        });

    /// <summary>A file's row can be dragged to another window; it starts as Windows starts a drag, a few pixels from the press.</summary>
    private void LetDrag(FrameworkElement view, string path)
    {
        Point? from = null;
        void Moved(object sender, MouseEventArgs e)
        {
            if (from is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
            var by = e.GetPosition(view) - start;
            if (Math.Abs(by.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(by.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            from = null;
            DragOut(view, path);
        }
        view.PreviewMouseLeftButtonDown += (_, e) => from = e.GetPosition(view);
        view.PreviewMouseLeftButtonUp += (_, _) => from = null;
        view.PreviewMouseMove += Moved;
        view.MouseLeave += (sender, e) => // a quick pull leaves the row before a move is reported in it
        {
            Moved(sender, e);
            from = null;
        };
    }

    /// <summary>Copy only, never move. The window covers every screen target, so it hides once the drag runs, and closes after it.</summary>
    private void DragOut(DependencyObject source, string path)
    {
        _dragging = true;
        try { _drag(source, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy, Hide); }
        finally { _dragging = false; }
        Dismiss();
    }

    private static void StartDrag(DependencyObject source, IDataObject data, DragDropEffects effects, Action started)
    {
        GiveFeedbackEventHandler running = (_, _) => started();
        DragDrop.AddGiveFeedbackHandler(source, running);
        try { DragDrop.DoDragDrop(source, data, effects); }
        finally { DragDrop.RemoveGiveFeedbackHandler(source, running); }
    }
}
