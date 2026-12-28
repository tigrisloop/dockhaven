using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>One line of the sheet: what it does, its keys and, for a menu command, the menus on the way to it.</summary>
internal sealed record SheetRow(string Label, string Keys, string Path = "");

/// <summary>
/// The shortcuts of the app in front (from its menus, as <see cref="MenuSearch"/> reads them) and Dockhaven's own, with a search
/// box. Opened by a held key it does not take the keyboard and closes when the key is let go, unless the person has clicked in
/// it; opened by its shortcut it takes the keyboard at once. Esc, a click outside or another app closes it.
/// </summary>
internal sealed class ShortcutSheetWindow : OverlayWindow
{
    private static ShortcutSheetWindow? _current;
    private readonly TextBox _box;
    private readonly Grid _columns = new();
    private readonly ScrollViewer _scroll;
    private readonly CancellationTokenSource _reading = new();
    // What a screen reader hears: the keyboard stays in the box, so the lists are never read by themselves.
    private readonly TextBlock _status = new() { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false, Focusable = false };
    private readonly DispatcherTimer _typing = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
    private string _heard = "";
    private DispatcherTimer? _watch;
    private IReadOnlyList<SheetRow> _app = [], _own = [];
    private string? _note = "MenuSearchReading"; // a UiText key: why there are no commands of the app
    private bool _inUse;

    internal ShortcutSheetWindow() : base(Ui.Solid("#66000000"))
    {
        Title = UiText.Get("SetPage_ShortcutSheet");
        var text = (Brush)Application.Current.Resources["TextPrimary"];
        var hint = (Brush)Application.Current.Resources["TextSecondary"];
        var (field, box) = SearchField(UiText.Get("ShortcutSheetSearch"), 18, text, hint, Brushes.Transparent);
        _box = box;
        AutomationProperties.SetName(box, UiText.Get("ShortcutSheetSearch"));
        field.Padding = new Thickness(18, 12, 18, 12);
        _scroll = new ScrollViewer
        {
            Content = _columns, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Max(200, Height * 0.7), Padding = new Thickness(8, 0, 8, 12)
        };
        var column = new StackPanel();
        column.Children.Add(field);
        column.Children.Add(_scroll);
        column.Children.Add(_status);
        _typing.Tick += (_, _) => Say();
        var card = new Border
        {
            CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Child = column,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = Width - 48
        };
        card.SetResourceReference(Border.BackgroundProperty, "WidgetPopupFill");
        card.SetResourceReference(Border.BorderBrushProperty, "DockBorderMaterial");
        card.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextPrimary");
        Root.Children.Add(card);
        box.TextChanged += (_, _) =>
        {
            _status.Text = ""; // the same first match is said again after the next pause
            Show(_app, _note, _own);
            _scroll.ScrollToTop();
        };
        // The keyboard stays in the box: the list is moved from there.
        box.PreviewKeyDown += (_, e) =>
        {
            var page = _scroll.ViewportHeight;
            var move = e.Key switch { Key.Up => -40, Key.Down => 40, Key.PageUp => -page, Key.PageDown => page, _ => 0 };
            if (move == 0) return;
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + move);
            e.Handled = true;
        };
        // A click in the sheet, or its own shortcut: the person is in it and it stays.
        Activated += (_, _) =>
        {
            _inUse = true;
            _watch?.Stop();
            Keyboard.Focus(_box);
        };
    }

    /// <summary>The key has been held long enough. <paramref name="stillHeld"/> catches a release that never arrived.</summary>
    internal static void ShowHeld(Func<bool> stillHeld)
    {
        // An open overlay (Quick Search, the sheet itself) is what the person is in: it is not covered.
        if (AnyOpen || !stillHeld()) return;
        var window = Create();
        window._watch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        window._watch.Tick += (_, _) => { if (!stillHeld()) window.LetGo(); };
        window.Present(activate: false);
        window._watch.Start();
    }

    /// <summary>The sheet's own shortcut: opens it with the keyboard in the search box, or closes it.</summary>
    internal static void Toggle()
    {
        var app = (App)Application.Current;
        var target = Front(app); // read before anything of ours comes up
        if (CloseIfOpen<ShortcutSheetWindow>()) return;
        Create(target).Present();
    }

    /// <summary>The key was released: closes the sheet unless the person is in it.</summary>
    internal static void LetGoOpen() => _current?.LetGo();

    /// <summary>Esc while the key is held: closes the sheet, also one the person has clicked in.</summary>
    internal static void CloseOpen() => _current?.Dismiss();

    private void LetGo()
    {
        if (!_inUse) Dismiss();
    }

    private static nint Front(App app) => WindowCommands.Target(app.FeatureDock?.WindowBehindKeys ?? 0);

    private static ShortcutSheetWindow Create(nint? before = null)
    {
        var app = (App)Application.Current;
        var target = before ?? Front(app);
        var window = _current = new ShortcutSheetWindow();
        var preferences = app.FeaturePreferences;
        void Own()
        {
            var shortcuts = app.Shortcuts;
            window.Show(window._app, window._note, OwnRows(preferences.Current, app.FeatureDock is not null,
                shortcuts is null ? [] : [.. shortcuts.Failed, .. shortcuts.LeftToFancyZones]));
        }
        // Registered after the shortcut host's own handler, so what it could not register is known by now.
        EventHandler changed = (_, _) => Own();
        preferences.Changed += changed;
        window.Closed += (_, _) =>
        {
            preferences.Changed -= changed;
            window._watch?.Stop();
            window._typing.Stop();
            window._reading.Cancel();
            if (_current == window) _current = null;
        };
        Own();
        var cancel = window._reading.Token;
        Task.Run(() => ReadApp(target, cancel), cancel).ContinueWith(read =>
        {
            if (!cancel.IsCancellationRequested) window.Show(read.Result.Rows, read.Result.Note, window._own);
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.FromCurrentSynchronizationContext());
        return window;
    }

    protected override void OnDismissing()
    {
        _watch?.Stop();
        _typing.Stop();
        if (_current == this) _current = null; // a new hold may open the next one while this one fades
    }

    /// <summary>Dockhaven's shortcuts that work now, in the order of Settings, Keyboard.</summary>
    internal static IReadOnlyList<SheetRow> OwnRows(DockSettings settings, bool fullDock, IReadOnlyCollection<string> unavailable) =>
    [
        .. ShortcutActions.Resolve(settings, fullDock)
            .Where(row => row.Active && !row.Action.BoxKey && !unavailable.Contains(row.Action.Id))
            .Select(row => new SheetRow(row.Action.Title(), row.Chord!.Value.Display))
    ];

    /// <summary>The menu commands of a window that show a shortcut, or why there are none. Slow: call it off the UI thread.</summary>
    internal static (IReadOnlyList<SheetRow> Rows, string? Note) ReadApp(nint window, CancellationToken cancel,
        Func<nint, bool>? elevated = null, Func<nint, CancellationToken, IReadOnlyList<AppCommand>>? read = null)
    {
        if (window == 0) return ([], "ShortcutSheetNoMenu");
        if ((elevated ?? NativeWindowTracker.IsElevated)(window)) return ([], "MenuSearchElevated");
        if (MenuSearch.IsHungAppWindow(window)) return ([], "MenuSearchNotResponding");
        var commands = (read ?? MenuSearch.Read)(window, cancel);
        if (commands.Count == 0) return ([], "ShortcutSheetNoMenu");
        SheetRow[] rows = [.. commands.Where(c => c.Shortcut.Length > 0).Select(c => new SheetRow(c.Label, c.Shortcut, c.Path)).Distinct()];
        return (rows, rows.Length == 0 ? "ShortcutSheetNoKeys" : null);
    }

    /// <summary>The rows that have every word of the query in their name, menus or keys.</summary>
    internal static IReadOnlyList<SheetRow> Filter(IReadOnlyList<SheetRow> rows, string query, CompareInfo compare)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return rows;
        return
        [
            .. rows.Where(row => words.All(word => compare.IndexOf($"{row.Path} {row.Label} {row.Keys}", word,
                CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0))
        ];
    }

    /// <summary>Two columns while the app in front has shortcuts; without them its reason stands above Dockhaven's.</summary>
    internal void Show(IReadOnlyList<SheetRow> app, string? note, IReadOnlyList<SheetRow> own)
    {
        (_app, _note, _own) = (app, note, own);
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        var query = _box.Text;
        var apps = Filter(app, query, compare);
        var mine = Filter(own, query, compare);
        _columns.Children.Clear();
        _columns.ColumnDefinitions.Clear();
        _columns.RowDefinitions.Clear();
        var two = apps.Count > 0 && mine.Count > 0;
        _columns.Width = Math.Min(two ? 860 : 520, Math.Max(320, Width - 80));
        _columns.ColumnDefinitions.Add(new ColumnDefinition());
        if (two) _columns.ColumnDefinitions.Add(new ColumnDefinition());
        _columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // A search that finds nothing says so, not why the app has no commands; while the menus are read that is not known yet.
        var typed = !string.IsNullOrWhiteSpace(query);
        var above = apps.Count == 0 && mine.Count == 0 && (note is null || typed && note != "MenuSearchReading")
            ? "ShortcutSheetNoMatch" : note;
        if (above is not null)
        {
            var message = Ui.Text(UiText.Get(above), 13, brushKey: "TextSecondary");
            message.TextWrapping = TextWrapping.Wrap;
            message.Margin = new Thickness(10, 4, 10, 10);
            Grid.SetColumnSpan(message, _columns.ColumnDefinitions.Count);
            _columns.Children.Add(message);
        }
        if (apps.Count > 0) Section(UiText.Get("ShortcutSheetApp"), apps, 0);
        if (mine.Count > 0) Section("Dockhaven", mine, two ? 1 : 0);

        // While typing: the first match, or why there is none, once the typing pauses.
        var first = typed ? apps.Concat(mine).FirstOrDefault() : null;
        _heard = first is not null ? $"{first.Label}, {first.Keys}" : above is null ? "" : UiText.Get(above);
        _typing.Stop();
        if (typed) _typing.Start();
        else Say();
    }

    private void Say()
    {
        _typing.Stop();
        ScreenReader.Announce(_status, _heard, polite: true);
    }

    private void Section(string title, IReadOnlyList<SheetRow> rows, int column)
    {
        var section = new StackPanel { Margin = new Thickness(10, 0, 10, 0) };
        var heading = Ui.Text(title, 15, FontWeights.SemiBold);
        heading.Margin = new Thickness(0, 0, 0, 6);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        section.Children.Add(heading);
        foreach (var row in rows)
        {
            // Keys read left to right also in Arabic.
            var keys = Ui.Text(row.Keys, 12, FontWeights.SemiBold);
            keys.FlowDirection = FlowDirection.LeftToRight;
            var cap = new Border { Child = keys, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            cap.SetResourceReference(Border.BackgroundProperty, "WidgetTrack");
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var label = Ui.Text(MenuResult.Shown(row.Label), 13); // an app's "Open..." keeps its dots in Arabic
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.ToolTip = row.Label;
            name.Children.Add(label);
            if (row.Path.Length > 0)
            {
                var path = Ui.Text(row.Path, 11, brushKey: "TextSecondary");
                path.TextTrimming = TextTrimming.CharacterEllipsis;
                name.Children.Add(path);
            }
            var line = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            DockPanel.SetDock(cap, Dock.Right);
            line.Children.Add(cap);
            line.Children.Add(name);
            section.Children.Add(line);
        }
        Grid.SetColumn(section, column);
        Grid.SetRow(section, 1);
        _columns.Children.Add(section);
    }
}
