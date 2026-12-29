using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Dockhaven.Widgets;

namespace Dockhaven;

/// <summary>
/// A full-screen layer over everything (AppGrid, QuickSearch, Window Overview): fades in, takes
/// the keyboard, and goes away on Esc, a click on the empty background or switching to another app.
/// </summary>
public abstract class OverlayWindow : Window
{
    private static OverlayWindow? _open;
    private bool _dismissing;
    protected readonly Grid Root = new();

    protected OverlayWindow(Brush background)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        GpuTransparency.Prepare(this);
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        Root.SetBinding(FrameworkElement.FlowDirectionProperty,
            new System.Windows.Data.Binding(nameof(UiText.FlowDirection)) { Source = UiText.Current });
        Root.Background = background;
        Root.Opacity = 0;
        Content = Root;
        Root.MouseLeftButtonUp += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, Root) || IsBackground(e.OriginalSource)) Dismiss();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (!OnEscape()) Dismiss();
        };
        Deactivated += (_, _) => { if (!KeepOpenWhenDeactivated) Dismiss(); };
    }

    protected virtual bool KeepOpenWhenDeactivated => false;

    /// <summary>Some overlay is showing (and not on its way out).</summary>
    internal static bool AnyOpen => _open is not null;

    /// <summary>Raised after an overlay has closed (its full-screen surface can be given back).</summary>
    public static event Action? AnyClosed;

    /// <summary>True when an overlay of this kind is showing (opening it again closes it).</summary>
    protected static bool CloseIfOpen<T>() where T : OverlayWindow
    {
        if (_open is T open)
        {
            open.Dismiss();
            return true;
        }
        _open?.Dismiss();
        return false;
    }

    /// <summary>Whether the desktop behind is blurred (AppGrid), not just dimmed.</summary>
    protected virtual bool Frosted => false;

    /// <summary>The colour laid over the blurred desktop (alpha = how strongly).</summary>
    protected virtual Color FrostTint => Color.FromArgb(0x73, 0x10, 0x11, 0x16);

    /// <summary>Whether the blur really is on (false where Windows can't; then draw a dark background).</summary>
    protected bool IsFrosted { get; private set; }

    /// <summary>Esc closes an inner layer first (an open folder); true when it did, so the overlay stays.</summary>
    protected virtual bool OnEscape() => false;

    /// <summary>Clicks on these elements count as clicks on the empty background.</summary>
    protected virtual bool IsBackground(object source) => false;

    /// <param name="activate">False leaves the keyboard where it is (a sheet shown while a key is held); a click then takes it.</param>
    protected void Present(bool activate = true)
    {
        _open = this;
        ShowActivated = activate;
        Show();
        if (activate) Activate();
        OnShown();
        if (activate && PresentationSource.FromVisual(this) is HwndSource source) SetForegroundWindow(source.Handle);
        // The first frame (building the whole grid) is drawn while still invisible; the fade starts after it, so it never skips.
        Motion.AfterFirstFrame(() =>
        {
            if (_dismissing) return;
            Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = Motion.Out });
            OnPresented();
            Motion.Measure(GetType().Name + " open");
        });
    }

    /// <summary>Right after the window appears, before anything moves (take the keyboard here).</summary>
    protected virtual void OnShown() { }

    /// <summary>Once the first frame is on screen: start the opening movement here.</summary>
    protected virtual void OnPresented() { }

    protected virtual void OnDismissing() { }

    public void Dismiss()
    {
        if (_dismissing) return;
        _dismissing = true;
        if (ReferenceEquals(_open, this)) _open = null;
        OnDismissing();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)) { EasingFunction = Motion.In };
        fade.Completed += (_, _) =>
        {
            Close();
            Dispatcher.BeginInvoke(() => AnyClosed?.Invoke(), DispatcherPriority.ApplicationIdle);
        };
        Root.BeginAnimation(OpacityProperty, fade);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is not HwndSource source) return;
        GpuTransparency.Apply(this);
        // The blurred desktop stays until the window closes, under the fading content.
        if (Frosted) IsFrosted = GpuTransparency.Frost(this, FrostTint, rounded: false);
        // Keep the overlay out of Alt+Tab.
        var style = GetWindowLongPtr(source.Handle, -20).ToInt64();
        SetWindowLongPtr(source.Handle, -20, new nint((style | 0x80) & ~0x40000));
    }

    /// <summary>A rounded search field with a placeholder.</summary>
    protected static (Border Field, TextBox Box) SearchField(string placeholder, double fontSize, Brush foreground, Brush hint, Brush fill)
    {
        var box = new TextBox
        {
            FontSize = fontSize,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = foreground,
            CaretBrush = foreground,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0)
        };
        var hintText = new TextBlock { Text = placeholder, FontSize = fontSize, Foreground = hint, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Margin = new Thickness(2, 0, 0, 0) };
        box.TextChanged += (_, _) => hintText.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var icon = Ui.Icon("IconSearch", fontSize * 0.8, hint, null);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 0, fontSize * 0.5, 0);
        var text = new Grid();
        text.Children.Add(hintText);
        text.Children.Add(box);
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(text);
        var field = new Border { Child = row, Background = fill, CornerRadius = new CornerRadius(fontSize * 0.6), Padding = new Thickness(fontSize * 0.6, fontSize * 0.35, fontSize * 0.6, fontSize * 0.35) };
        return (field, box);
    }

    protected static bool Matches(string name, string query) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}

/// <summary>Remembers the app list between openings so the overlays open instantly; refreshed in the background.</summary>
internal static class AppList
{
    private static List<InstalledApp>? _apps;
    private static Task<List<InstalledApp>>? _loading;

    public static List<InstalledApp>? Cached => _apps;
    public static DateTime CachedAt { get; private set; }

    public static Task<List<InstalledApp>> RefreshAsync()
    {
        if (_loading is { IsCompleted: false }) return _loading;
        _loading = AppCatalog.LoadAsync();
        _loading.ContinueWith(t =>
        {
            _apps = t.Result;
            CachedAt = DateTime.UtcNow;
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.FromCurrentSynchronizationContext());
        return _loading;
    }
}

/// <summary>A search box for apps, files, Windows actions and quick sums. <see cref="QuickSearchEngine"/> finds, this window shows.</summary>
public sealed partial class QuickSearchWindow : OverlayWindow
{
    private readonly TextBox _box;
    private readonly ItemsControl _list = ResultList();
    private readonly TextBlock _resultAnnouncement = new() { Opacity = 0, Height = 1, IsHitTestVisible = false };
    private readonly Border _card;
    private readonly DispatcherTimer _debounce;
    private List<InstalledApp>? _apps = AppList.Cached;
    private List<SearchWidget.Entry>? _files;
    private CancellationTokenSource? _indexing;
    private CancellationTokenSource? _search;
    private QuickSearchEngine _engine;
    private readonly IQuickSource[] _sources;   // all of the engine's; a view takes some of them
    private QuickSearchEngine? _menus;          // for a ">" search, made at the first one
    private Action<MenuResult> _runMenu = MenuSearch.Run;
    private Func<string, bool> _launch = Ui.TryOpen;
    private Action<string> _preview;            // how a file result is shown first
    private Func<string, System.IO.DriveType>? _drive = null; // what kind a drive is (none: Windows is asked)
    private Action _indexSettings = WindowsSearchIndex.OpenSettings;
    private Func<ModifierKeys> _modifiers = () => Keyboard.Modifiers;
    private WindowsSearchIndex? _windows;       // the Windows index, for as long as this window is open
    private EverythingIpc? _everything;         // and Everything, where it runs
    private FileNameIndex? _ownIndex;           // and Dockhaven's own list of names, when it is on
    private Action<WindowCommandId, nint> _windowCommand = WindowCommands.Run;
    private readonly List<Row> _rows = [];      // the ones that can be picked, top to bottom
    private readonly List<Key> _held = [];      // keys pressed before the rows for this text were in
    private string _shownFor = "";              // the text the rows answer
    private bool _complete = true;
    private bool _settled;                      // the first row can no longer change
    private IReadOnlyList<QuickResult> _results = [];
    private string? _chosenResult;
    private int _selected;
    private Point? _pointer;
    private Task? _awaited;                     // the fetch the shown answer waits for

    /// <summary>
    /// The window that was in front when Quick Search opened, for commands that act on it (<see cref="WindowCommands.Target"/>).
    /// </summary>
    internal nint WindowBefore { get; private init; }

    public static void Toggle()
    {
        // Read before anything of ours comes up.
        var before = WindowCommands.Target((Application.Current as App)?.FeatureDock?.WindowBehindKeys ?? 0);
        if (CloseIfOpen<QuickSearchWindow>()) return;
        using var busy = UiWatchdog.Doing(UiWork.Search);
        new QuickSearchWindow { WindowBefore = before }.Present();
    }

    private QuickSearchWindow() : base(Ui.Solid("#01000000"))
    {
        var text = (Brush)Application.Current.Resources["TextPrimary"];
        var hint = (Brush)Application.Current.Resources["TextSecondary"];
        var (field, box) = SearchField(QuickSearchActions.Hint, 22, text, hint, Brushes.Transparent);
        _box = box;
        System.Windows.Automation.AutomationProperties.SetName(box, QuickSearchActions.Hint);
        field.Padding = new Thickness(18, 14, 18, 14);
        var column = new StackPanel();
        column.Children.Add(field);
        column.Children.Add(ViewTabs());
        var features = ((App)Application.Current).FeaturePreferences.Current;
        // The strip (weather, now playing, next prayer) shows while the box is empty; it gives the room back as soon as results appear.
        if (features.QuickSearchStrip)
        {
            _strip = new QuickSearchStrip();
            column.Children.Add(_strip);
        }
        // The card starts 22% down the screen; past this height the list scrolls instead of running off it.
        _list.MaxHeight = Math.Max(150, Height * 0.78 - 190);
        column.Children.Add(_list);
        column.Children.Add(_resultAnnouncement);
        _card = new Border
        {
            Width = 680,
            CornerRadius = new CornerRadius(18),
            BorderThickness = new Thickness(1),
            Child = column,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, Height * 0.22, 0, 0),
            Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Direction = 270, Opacity = 0.4 }
        };
        _card.SetResourceReference(Border.BackgroundProperty, "WidgetPopupFill");
        _card.SetResourceReference(Border.BorderBrushProperty, "DockBorderMaterial");
        Root.Children.Add(_card);
        // Read once per opening, by the first source that needs it (they run off the UI thread).
        var scores = new Lazy<Dictionary<string, double>>(AppUsage.Scores);
        var options = features.WidgetOptions;
        var calculator = new CalculatorSource(TimeProvider.System, RegionUnits.Metric, RegionUnits.IsFahrenheit(options.TemperatureUnit),
            options.CurrencyCustom, RegionInfo.CurrentRegion.ISOCurrencySymbol, DailyRates.Shared);
        var fileSearch = features.FileSearch?.Clean() ?? new();
        if (!fileSearch.Off) _windows = new WindowsSearchIndex();
        if (!fileSearch.EverythingOff) _everything = new EverythingIpc();
        if (fileSearch.OwnIndex) _ownIndex = FileNameIndex.Shared;
        _preview = path => Files.FilePreviewWindow.Open(path, actions: FileActions(path, target => _launch(target), _drive));
        _sources = [calculator, new WebSource(WebSearchKeywords.Clean(features.WebKeywords)), new ActionSource(() => scores.Value),
            new AppSource(() => _apps, () => scores.Value), new FileSource(() => _view == QuickSearchView.Files ? _files?.Where(file => !file.IsApp).ToList() : _files, () => scores.Value, fileSearch.Excludes),
            new EverythingSource(() => _everything, fileSearch, () => scores.Value),
            new WindowsSearchSource(() => _windows, fileSearch, contents: false, () => scores.Value),
            new FileNameSource(() => _ownIndex, fileSearch, () => scores.Value),
            new WindowsSearchSource(() => _windows, fileSearch, contents: true),
            new WindowCommandSource(() => scores.Value)];
        _engine = new(_sources);
        _debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(90) };
        _debounce.Tick += (_, _) => Query();
        box.TextChanged += (_, _) =>
        {
            if (_strip is not null) _strip.Visibility = StripShows ? Visibility.Visible : Visibility.Collapsed;
            _search?.Cancel();
            _held.Clear();
            _chosenResult = null;
            _debounce.Stop();
            _debounce.Start();
        };
        box.PreviewKeyDown += Box_KeyDown;
        PreviewKeyDown += (_, e) => { if (Shortcut(e.Key, e.SystemKey, _modifiers(), e.IsRepeat)) e.Handled = true; };
        var cancel = _indexing = new CancellationTokenSource();
        var ui = TaskScheduler.FromCurrentSynchronizationContext();
        AppList.RefreshAsync().ContinueWith(t =>
        {
            if (cancel.IsCancellationRequested) return;
            _apps = t.Result;
            if (_box.Text.Length > 0) Query();
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, ui);
        Task.Run(() => SearchWidget.Collect(cancel.Token), cancel.Token).ContinueWith(t =>
        {
            if (cancel.IsCancellationRequested) return;
            _files = t.Result;
            if (_box.Text.Length > 0) Query();
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, ui);
    }

    protected override void OnShown()
    {
        _box.Focus();
        _windows?.Warm();   // the connection is open by the time the first letters are in
        Query();            // the pins and recent searches under the empty box
    }

    protected override void OnDismissing()
    {
        Root.IsHitTestVisible = false;
        StopSearch();
    }

    protected override void OnClosed(EventArgs e)
    {
        StopSearch();
        base.OnClosed(e);
    }

    private QuickSearchStrip? _strip;

    private void StopSearch()
    {
        _clipboard.Changed -= ClipsChanged; // the list of copies outlives every window
        _strip?.Dispose();
        _strip = null;
        _debounce.Stop();
        _search?.Cancel();
        _indexing?.Cancel();
        _files = null;
        _windows?.Dispose();
        _windows = null;
        _everything?.Dispose();
        _everything = null;
    }

    private void Box_KeyDown(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) || e.Key == Key.Apps)
        {
            e.Handled = Press(Key.Apps);
            return;
        }
        // Ctrl+Enter opens a file in its own app; it travels as LineFeed, the key it types.
        var key = e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control ? Key.LineFeed : e.Key;
        if (key != Key.LineFeed && (key is not (Key.Down or Key.Up or Key.Enter) || Keyboard.Modifiers != ModifierKeys.None)) return;
        e.Handled = true;
        if (key is not (Key.Enter or Key.LineFeed) || !e.IsRepeat) Press(key);
    }

    /// <summary>
    /// Acts on the rows when they answer what is typed; else the key waits for the answer, so typing never waits for a source.
    /// Enter also waits for the slowest source, unless the user picked a row or the first one can no longer change. False when
    /// the key is not ours.
    /// </summary>
    private bool Press(Key key)
    {
        if (_indexing?.IsCancellationRequested == true) return true;   // closing
        if (_held.Count == 0 && _shownFor == _box.Text.Trim() && (_complete || _rows.Count > 0 && (key is not (Key.Enter or Key.LineFeed) || _rows[_selected].Id == _chosenResult || _settled && _chosenResult is null))) return Act(key);
        _held.Add(key);
        if (_debounce.IsEnabled) Query();
        return true;
    }

    private bool Act(Key key)
    {
        if (_rows.Count == 0) return false;
        if (key == Key.Enter) _rows[_selected].Open();
        else if (key == Key.LineFeed) (_rows[_selected].InApp ?? _rows[_selected].Open)();
        else if (key is Key.Down or Key.Up)
        {
            Choose((_selected + (key == Key.Up ? -1 : 1) + _rows.Count) % _rows.Count);
            Reveal(_selected);
        }
        else
        {
            if (_rows[_selected].Menu.Length == 0 || Reveal(_selected) is not { ContextMenu: { } menu } view) return false;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.PlacementTarget = view;
            menu.IsOpen = true;
        }
        return true;
    }

    private void Query()
    {
        _debounce.Stop();
        _search?.Cancel();
        var query = _box.Text.Trim();
        if (_view == QuickSearchView.Clipboard) ShowClipboard(query);
        else if (query.Length == 0)
        {
            _held.Clear();
            ShowShelf();
        }
        else Search(query, (_search = new CancellationTokenSource()).Token);
    }

    // "async void" on purpose: a failure while the rows are built or a held key opens one reaches the app's handler.
    private async void Search(string query, CancellationToken cancel) =>
        await (AsksMenus(query) ? _menus ??= new(new MenuSource(WindowBefore)) : ViewEngine()).SearchAsync(query, found => Fill(query, found), cancel,
            // The picked row of this same text only: one picked from older rows does not answer what is typed now.
            () => _shownFor == query ? _results.FirstOrDefault(result => result.Id == _chosenResult) : null);

    private void Fill(string query, QuickSnapshot found)
    {
        var rows = (_results = found.Results).Select(RowFor).ToList();
        var lines = rows.ToList();
        // The note sits above the web search.
        var waiting = found.Indexing ? "SearchIndexing" : !found.Complete && AsksMenus(query) ? "MenuSearchReading" : null;
        if (waiting is not null) lines.Insert(found.Results is [.., WebResult { Keyword: false }] ? lines.Count - 1 : lines.Count, Note(UiText.Get(waiting)));
        if (found.Results.OfType<SumResult>().FirstOrDefault()?.Pending is { } pending && pending != _awaited) AskAgainAfter(_awaited = pending);
        Put(query, rows, lines, found.Complete, found.TopSettled);
    }

    /// <summary>A line that cannot be picked: it only says something.</summary>
    private Row Note(string text)
    {
        var note = new Row("", text, "", null, () => { });
        note.Build = () => View(note);
        return note;
    }

    /// <summary>Puts an answer on screen: <paramref name="rows"/> can be picked, <paramref name="lines"/> are what is listed.</summary>
    private void Put(string query, List<Row> rows, List<Row> lines, bool complete = true, bool settled = false)
    {
        _rows.Clear();
        _rows.AddRange(rows);
        _shownFor = query;
        _complete = complete;
        _settled = settled;
        _list.ItemsSource = lines;
        Select(_chosenResult is null ? 0 : _rows.FindIndex(row => row.Id == _chosenResult));
        if (_rows.Count > 0) Reveal(_selected);   // a new answer starts at its top, or at the picked row
        // Enter alone does not wait for files under a row that stays first; arrows move in the whole list.
        if (!complete && !(_settled && _chosenResult is null && _held is [Key.Enter or Key.LineFeed, ..])) return;
        var keys = _held.ToArray();
        _held.Clear();
        foreach (var key in keys)
            if (_indexing?.IsCancellationRequested != true) Act(key);
    }

    /// <summary>The exchange rates are on their way: the same text is asked again when they are in.</summary>
    private void AskAgainAfter(Task pending) => pending.ContinueWith(_ => Dispatcher.BeginInvoke(() =>
    {
        if (_indexing?.IsCancellationRequested != true && !_debounce.IsEnabled && _box.Text.Trim().Length > 0) Query();
    }), TaskScheduler.Default);

    private static string SumDetail(SumResult sum) => sum.Copy is null ? sum.Detail
        : sum.Detail.Length == 0 ? UiText.Get("QuickSearchCopy") : sum.Detail + " · " + UiText.Get("QuickSearchCopy");

    private Row RowFor(QuickResult result)
    {
        Row row = result switch
        {
            SumResult sum => new(sum.Id, sum.Value, SumDetail(sum), () => Ui.Icon("IconCalculator", 18), () =>
            {
                if (sum.Copy is not { } copied) return;
                try { Clipboard.SetText(copied); } catch (COMException) { }
                Remember();
                Dismiss();
            }),
            WebResult web => new(web.Id, web.Title, web.Detail, () => Ui.Icon("IconGlobe", 18), () =>
            {
                Dismiss();
                if (Open(web.Url)) Remember();
            }),
            ActionResult match => ActionRow(match),
            WindowResult match => new(match.Id, match.Title, UiText.Get("WindowCommands_Kind"), () => Ui.Icon("IconLayout", 18), () =>
            {
                Dismiss();
                _windowCommand(match.Command.Id, WindowBefore);
                AppUsage.Record(match.Command.UsageKey);
                Remember();
            }),
            AppResult { App: var app } => new(result.Id, app.Name, UiText.Get("SearchApp"),
                () => new Image { Source = NotificationApps.Icon(app.Id), Width = 28, Height = 28 }, () =>
                {
                    Dismiss();
                    _launchApp(InstalledApp.ShellPrefix + app.Id);
                    AppUsage.Record(app.Id);
                    Remember();
                }, QuickSearchPins.TargetOf(app) is { } pinned ? [ShelfPin(app.Name, pinned)] : []),
            FileResult { File: var file } => FileRow(result.Id, file),
            IndexOffResult => new(result.Id, UiText.Get("FileSearchOff"), UiText.Get("FileSearchOffHint"), () => Ui.Icon("IconSearch", 18), () =>
            {
                Dismiss();
                _indexSettings();
            }),
            MenuResult menu => new(menu.Id, menu.Title, menu.Detail, () => Ui.Icon("IconApps", 18), () =>
            {
                Remember();
                Dismiss();
                _runMenu(menu);
            }),
            MenuNote note => new(note.Id, note.Title, "", null, () => { }),
            _ => throw new InvalidOperationException("Unknown Quick Search result.")
        };
        row.Build = () => View(row);
        return row;
    }

    private Row ActionRow(ActionResult match)
    {
        var action = match.Action;
        var isCommand = action.Kind == SettingsKind.Command;
        var isWorkspace = action.Kind == SettingsKind.Workspace;
        var isPlugin = action.Kind == SettingsKind.Plugin;
        var isOwnPage = action.Kind == SettingsKind.Dockhaven;
        return new(match.Id, match.Title, SettingsCatalog.KindLabel(action.Kind), () => Ui.Icon(action.Icon, 18), () =>
        {
            Dismiss();
            var opened = true;
            // A command asks first (restart, shut down, sign out, empty bin) and only ever runs from Enter or a click.
            if (isCommand && Enum.TryParse<SystemCommandId>(action.Target[QuickSearchActions.CommandPrefix.Length..], out var id)
                && WindowsCommands.All.FirstOrDefault(c => c.Id == id) is { } command) opened = WindowsCommands.Run(command);
            else if (isWorkspace) { if (Workspaces.IdOf(action.Target) is { } workspaceId) ((App)Application.Current).RunWorkspace(workspaceId, openAgain: false); }
            else if (isPlugin) { if (Plugins.ActionFor(action.Target) is { } requested) Plugins.Run(requested, Ui.ShowHud); }
            else if (isOwnPage) ((App)Application.Current).ShowSettings(action.Target[FeaturePage.TargetPrefix.Length..]);
            else opened = !isCommand && Open(action.Target);
            // A command the user said no to was not used.
            if (!opened) return;
            AppUsage.Record(AppUsage.KeyOf(action.Target));
            Remember();
        }, isCommand || isWorkspace || isPlugin || isOwnPage ? []
            : [(PinLabel, () => ((App)Application.Current).PinSearchResult(action.Target, match.Title)), ShelfPin(match.Title, action.Target)]);
    }

    /// <summary>
    /// A file is shown in the preview first; an app and a folder open at once. Ctrl+Enter and "Open" go to the file's own app,
    /// and what may not be launched (a script, a network path) offers its folder only.
    /// </summary>
    private Row FileRow(string id, SearchWidget.Entry file)
    {
        void InApp()
        {
            Dismiss();
            if (FileSource.Opens(file.Path) is not { } target) return;
            _launch(target);
            AppUsage.Record(AppUsage.FileKey(file.Path));
            Remember();
        }
        void Open()
        {
            // Asked only now, never while the rows are built: a folder on a slow drive must not hold up typing.
            // A drive elsewhere is not asked even that: the preview asks the person before anything reaches over the network.
            if (file.IsApp || ShortcutPolicy.IsLocalFullPath(file.Path) && !Files.FilePreviewWindow.NeedsClick(file.Path, _drive, cloud: false)
                && System.IO.Directory.Exists(file.Path)) { InApp(); return; }
            Dismiss();
            _preview(file.Path);
            AppUsage.Record(AppUsage.FileKey(file.Path));
            Remember();
        }
        (string Name, Action Run) location = (UiText.Get("AppGridShowLocation"), () =>
        {
            if (FileSource.Folder(System.IO.Path.GetDirectoryName(file.Path)) is { } folder) _launch(folder);
        });
        return new(id, file.Name, file.IsApp ? UiText.Get("SearchApp") : System.IO.Path.GetDirectoryName(file.Path) ?? "", () => FilePicture(file.Path, file.IsApp), Open,
            ShortcutPolicy.Allowed(file.Path)
                ? [(UiText.Get("OpenItem"), InApp), (PinLabel, () => ((App)Application.Current).PinSearchResult(file.Path, file.Name)), ShelfPin(file.Name, file.Path), location]
                : [location])
        { InApp = InApp, DragPath = !file.IsApp && ShortcutPolicy.IsLocalFullPath(file.Path) ? file.Path : null };
    }

    /// <summary>
    /// A picture of a file on a share or in the cloud would read it on the window's thread: those get the plain one. A disk
    /// other than Windows' own may be asleep and take seconds to wake: there the icon comes from the name alone.
    /// </summary>
    private static FrameworkElement FilePicture(string path, bool isApp) =>
        !isApp && ShortcutPolicy.IsLocalFullPath(path) && !FileSource.OnSystemDrive(path)
            ? ApplicationIconProvider.GetForKind(path) is { } kind ? new Image { Source = kind, Width = 28, Height = 28, Stretch = Stretch.Uniform } : Ui.Icon("IconFile", 18)
        : Files.FilePreviewWindow.NeedsClick(path) ? Ui.Icon("IconFile", 18) : Ui.FileIcon(path, 28);

    /// <summary>
    /// What the preview of a search result offers: the file's app where a launch is allowed, and its folder. For a file on a drive
    /// elsewhere nothing is asked while the buttons are made: "Open" looks when it is pressed.
    /// </summary>
    internal static (string Name, Action Run)[] FileActions(string path, Action<string> launch, Func<string, System.IO.DriveType>? drive = null)
    {
        var actions = new List<(string Name, Action Run)>();
        var elsewhere = Files.FilePreviewWindow.NeedsClick(path, drive, cloud: false);
        if (elsewhere ? ShortcutPolicy.Allowed(path) : FileSource.Opens(path) == path)
            actions.Add((UiText.Get("OpenItem"), () => { if (FileSource.Opens(path) is { } target) launch(target); }));
        if (FileSource.Folder(System.IO.Path.GetDirectoryName(path)) is { } folder) actions.Add((UiText.Get("AppGridShowLocation"), () => launch(folder)));
        return [.. actions];
    }

    /// <summary>Opens a web address or a Windows page; anything a launch is not allowed for stays shut. False when nothing opened.</summary>
    private bool Open(string target) => ShortcutPolicy.Allowed(target) && _launch(target);

    private static string PinLabel => DesktopWidgets.Desk.L("Dock'a sabitle", "Pin to dock", "تثبيت على الشريط");

    /// <summary>The list builds the controls of a row only when it comes into sight.</summary>
    private static ItemsControl ResultList()
    {
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
        scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
        scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        scroll.SetValue(FocusableProperty, false);
        scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        var list = new ItemsControl
        {
            Focusable = false,
            Margin = new Thickness(8, 0, 8, 8),
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel))),
            ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(RowHost)) },
            Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = scroll }
        };
        VirtualizingPanel.SetIsVirtualizing(list, true);
        return list;
    }

    /// <summary>Scrolls a row into sight, building it if the list had not, and gives its control.</summary>
    private Border? Reveal(int index)
    {
        _list.UpdateLayout();
        if (Panel(_list) is { } panel && _list.ItemsSource is List<Row> lines) panel.BringIndexIntoViewPublic(lines.IndexOf(_rows[index]));
        _list.UpdateLayout();
        return _rows[index].View;

        static VirtualizingStackPanel? Panel(DependencyObject root)
        {
            if (root is VirtualizingStackPanel found) return found;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                if (Panel(VisualTreeHelper.GetChild(root, i)) is { } deeper) return deeper;
            return null;
        }
    }

    private FrameworkElement View(Row row)
    {
        if (row.Icon is null)
        {
            var note = Ui.Text(row.Title, 11.5, brushKey: "TextSecondary");
            note.Margin = new Thickness(12, 4, 0, 4);
            return note;
        }
        var icon = row.Icon();
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var iconBox = new Grid { Width = 28, Height = 28, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        iconBox.Children.Add(icon);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = Ui.Text(row.Title, 14, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(name);
        if (row.Detail.Length > 0)
        {
            var sub = Ui.Text(row.Detail, 11.5, brushKey: "TextSecondary");
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(sub);
        }
        var content = new DockPanel();
        DockPanel.SetDock(iconBox, Dock.Left);
        content.Children.Add(iconBox);
        var view = new Border { Child = content, Padding = new Thickness(12, 7, 12, 7), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        ScreenReader.Press(view, () => row.Name, row.Open);
        // A row that has the keyboard itself (Tab, a screen reader) takes Ctrl+Enter as the box does.
        view.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || _modifiers() != ModifierKeys.Control || e.OriginalSource != view) return;
            e.Handled = true;
            if (!e.IsRepeat) (row.InApp ?? row.Open)();
        };
        if (row.Menu.Length > 0)
        {
            var menu = new ContextMenu { PlacementTarget = view };
            foreach (var action in row.Menu)
            {
                var item = new MenuItem { Header = action.Name };
                item.Click += (_, _) => { Dismiss(); action.Run(); };
                menu.Items.Add(item);
            }
            view.ContextMenu = menu;
            var more = new Button { Content = "⋯", Width = 30, Height = 28, Margin = new Thickness(8, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(more,
                DesktopWidgets.Desk.L("Diğer işlemler", "More actions", "إجراءات أخرى") + " · " + row.Title);
            more.Click += (_, _) =>
            {
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            DockPanel.SetDock(more, Dock.Right);
            content.Children.Add(more);
        }
        content.Children.Add(text);
        if (row.DragPath is { } dragged) LetDrag(view, dragged);
        view.GotKeyboardFocus += (_, _) => Choose(_rows.IndexOf(row));
        view.MouseEnter += (_, e) => PointerOver(row, e.GetPosition(this));
        view.MouseMove += (_, e) => PointerOver(row, e.GetPosition(this));
        view.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            row.Open();
        };
        return view;
    }

    /// <summary>
    /// Only a pointer that moves picks a row. One that rests is reported too, when the list appears or scrolls under it.
    /// </summary>
    private void PointerOver(Row row, Point at)
    {
        var moved = _pointer is { } last && last != at;
        _pointer = at;
        if (moved && _chosenResult != row.Id) Choose(_rows.IndexOf(row));
    }

    private void Choose(int index)
    {
        if (index < 0 || index >= _rows.Count) return;
        Select(index);
        _chosenResult = _rows[_selected].Id;
        if (_box.IsKeyboardFocused) ScreenReader.Announce(_resultAnnouncement, _rows[_selected].Name);
    }

    private void Select(int index)
    {
        _selected = Math.Clamp(index, 0, Math.Max(0, _rows.Count - 1));
        for (var i = 0; i < _rows.Count; i++) _rows[i].Selected = i == _selected;
    }

    /// <summary>One line of the list: a result, or the note under them (no icon). Its controls live only while it is in sight.</summary>
    private sealed class Row(string id, string title, string detail, Func<FrameworkElement>? icon, Action open, params (string Name, Action Run)[] menu)
    {
        private bool _selected;

        public string Id => id;
        public string Title => title;
        public string Detail => detail;
        public Func<FrameworkElement>? Icon => icon;
        public Action Open => open;
        /// <summary>Ctrl+Enter, where it is not the same as <see cref="Open"/>.</summary>
        public Action? InApp { get; init; }
        /// <summary>The file this row can be dragged out as.</summary>
        public string? DragPath { get; init; }
        public (string Name, Action Run)[] Menu => menu;
        /// <summary>What a screen reader says.</summary>
        public string Name => detail.Length == 0 ? title : title + ", " + detail;
        public Func<FrameworkElement> Build { get; set; } = null!;
        public Border? View { get; private set; }

        public bool Selected
        {
            set
            {
                _selected = value;
                Paint();
            }
        }

        public FrameworkElement Show()
        {
            var built = Build();
            View = built as Border;
            Paint();
            return built;
        }

        private void Paint()
        {
            if (View is null) return;
            if (_selected) View.SetResourceReference(Border.BackgroundProperty, "SurfaceSelected");
            else View.Background = Brushes.Transparent;
        }

    }

    private sealed class RowHost : Decorator
    {
        public RowHost() => DataContextChanged += (_, e) => Child = (e.NewValue as Row)?.Show();
    }
}

/// <summary>All open windows side by side as live thumbnails; click one to switch to it.</summary>
public sealed class WindowOverviewWindow : OverlayWindow
{
    private const double Gap = 34;
    private const double TitleHeight = 30;
    private static readonly Brush Dim = Ui.Solid("#C80B0C10");
    private readonly IReadOnlyList<TrackedWindow> _windows;
    private readonly Canvas _canvas = new();
    private readonly List<nint> _thumbnails = [];

    public static void Toggle(IEnumerable<TrackedWindow> windows)
    {
        if (CloseIfOpen<WindowOverviewWindow>()) return;
        new WindowOverviewWindow(windows.Where(w => IsWindow(w.Handle)).ToList()).Present();
    }

    private WindowOverviewWindow(IReadOnlyList<TrackedWindow> windows) : base(Dim)
    {
        _windows = windows;
        Root.Children.Add(_canvas);
        if (windows.Count == 0)
        {
            var empty = new TextBlock { Text = UiText.Get("WindowOverviewEmpty"), Foreground = Ui.WhiteSoft, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Root.Children.Add(empty);
        }
    }

    protected override bool IsBackground(object source) => ReferenceEquals(source, _canvas);

    protected override void OnPresented()
    {
        if (_windows.Count == 0 || PresentationSource.FromVisual(this) is not HwndSource source) return;
        var scale = source.CompositionTarget?.TransformToDevice.M11 ?? 1;
        var area = new Rect(70, 70, Width - 140, Height - 70 - 150); // room for the dock
        var count = _windows.Count;
        var (columns, rows) = (1, count);
        var best = 0.0;
        for (var c = 1; c <= count; c++)
        {
            var r = (int)Math.Ceiling(count / (double)c);
            var w = (area.Width - Gap * (c - 1)) / c;
            var h = (area.Height - Gap * (r - 1)) / r - TitleHeight;
            var size = Math.Min(w, h * 1.6);
            if (size > best)
            {
                best = size;
                (columns, rows) = (c, r);
            }
        }
        var cellWidth = (area.Width - Gap * (columns - 1)) / columns;
        var cellHeight = (area.Height - Gap * (rows - 1)) / rows;
        // Center a short last row and the whole block vertically.
        var usedHeight = rows * cellHeight + (rows - 1) * Gap;
        var top = area.Top + (area.Height - usedHeight) / 2;
        for (var i = 0; i < count; i++)
        {
            var row = i / columns;
            var inRow = row == rows - 1 ? count - row * columns : columns;
            var rowWidth = inRow * cellWidth + (inRow - 1) * Gap;
            var left = area.Left + (area.Width - rowWidth) / 2 + (i % columns) * (cellWidth + Gap);
            AddCell(_windows[i], new Rect(left, top + row * (cellHeight + Gap), cellWidth, cellHeight), source.Handle, scale);
        }
    }

    private void AddCell(TrackedWindow window, Rect cell, nint host, double scale)
    {
        var frame = new Rect(cell.X, cell.Y, cell.Width, cell.Height - TitleHeight);
        var picture = frame;
        var minimized = NativeWindowTracker.IsMinimized(window.Handle);
        nint thumbnail = 0;
        if (!minimized && DwmRegisterThumbnail(host, window.Handle, out thumbnail) == 0 && thumbnail != 0
            && DwmQueryThumbnailSourceSize(thumbnail, out var size) == 0 && size.Width > 0 && size.Height > 0)
        {
            var fit = Math.Min(frame.Width / size.Width, frame.Height / size.Height);
            var w = size.Width * fit;
            var h = size.Height * fit;
            picture = new Rect(frame.X + (frame.Width - w) / 2, frame.Bottom - h, w, h);
            var properties = new ThumbnailProperties
            {
                Flags = 0x1 | 0x4 | 0x8 | 0x10, // destination, opacity, visible, client area only
                Destination = new NativeRect((int)(picture.Left * scale), (int)(picture.Top * scale), (int)(picture.Right * scale), (int)(picture.Bottom * scale)),
                Opacity = 255,
                Visible = true,
                SourceClientAreaOnly = false
            };
            DwmUpdateThumbnailProperties(thumbnail, ref properties);
            _thumbnails.Add(thumbnail);
        }
        else
        {
            if (thumbnail != 0) DwmUnregisterThumbnail(thumbnail);
            // Minimized windows have no live picture: show the app icon on a card instead.
            var w = Math.Min(frame.Width, 260);
            var h = Math.Min(frame.Height, 170);
            picture = new Rect(frame.X + (frame.Width - w) / 2, frame.Bottom - h, w, h);
            var icon = window.ExecutablePath is { } exe ? Ui.FileIcon(exe, 64) : Ui.Icon("IconApps", 48, Ui.White, null);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            var card = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(12), Background = Ui.Solid("#33FFFFFF"), Child = icon, IsHitTestVisible = false };
            Canvas.SetLeft(card, picture.X);
            Canvas.SetTop(card, picture.Y);
            _canvas.Children.Add(card);
        }

        // A frame drawn around the picture on hover; it also takes the click.
        var outline = new Border
        {
            Width = picture.Width + 12,
            Height = picture.Height + 12,
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(3),
            BorderBrush = Brushes.Transparent,
            Background = Ui.Solid("#01FFFFFF"),
            Cursor = Cursors.Hand
        };
        Canvas.SetLeft(outline, picture.X - 6);
        Canvas.SetTop(outline, picture.Y - 6);
        var accent = Ui.Solid("#FF0A84FF");
        outline.MouseEnter += (_, _) => outline.BorderBrush = accent;
        outline.MouseLeave += (_, _) => outline.BorderBrush = Brushes.Transparent;
        outline.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Dismiss();
            NativeWindowTracker.Activate(window.Handle);
        };
        _canvas.Children.Add(outline);

        var icon16 = window.ExecutablePath is { } path ? Ui.FileIcon(path, 18) : new Border();
        icon16.Margin = new Thickness(0, 0, 7, 0);
        icon16.VerticalAlignment = VerticalAlignment.Center;
        var title = new TextBlock { Text = window.Title, Foreground = Ui.White, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, MaxWidth = Math.Max(60, cell.Width - 40) };
        var label = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };
        label.Children.Add(icon16);
        label.Children.Add(title);
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(label, cell.X + (cell.Width - label.DesiredSize.Width) / 2);
        Canvas.SetTop(label, frame.Bottom + 10);
        _canvas.Children.Add(label);
    }

    protected override void OnDismissing()
    {
        foreach (var thumbnail in _thumbnails) DwmUnregisterThumbnail(thumbnail);
        _thumbnails.Clear();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThumbnailProperties
    {
        public uint Flags;
        public NativeRect Destination;
        public NativeRect Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool SourceClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect(int left, int top, int right, int bottom)
    {
        public int Left = left, Top = top, Right = right, Bottom = bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int Width, Height; }

    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out NativeSize size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref ThumbnailProperties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
}
