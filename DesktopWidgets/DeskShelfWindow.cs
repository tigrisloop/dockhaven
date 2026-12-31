using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven.DesktopWidgets;

/// <summary>
/// One desktop shelf in its own window, part of the desktop like a widget: glass, its shortcuts, and its folder views with one
/// watcher each. Drag it by anything that is not a button; files dropped on it go to <see cref="DeskShelfHost"/>.
/// </summary>
internal sealed class DeskShelfWindow : Window
{
    private const double Shadow = DeskWidgetWindow.Shadow;
    /// <summary>The height of a rolled-up shelf, and what a message adds to it, in DIPs.</summary>
    internal const double RolledHeight = 52, MessageHeight = 40;
    private const double TileWidth = 78, TileHeight = 70;
    private static readonly Brush FocusFill = Frozen(Color.FromArgb(0x99, 0x0A, 0x84, 0xFF));

    private sealed record ViewTag(string Folder);

    private readonly DeskShelfHost _host;
    private readonly DeskCardFace _face = new();
    private readonly TextBlock _name = DeskUi.T("", 13, FontWeights.SemiBold);
    private readonly TextBlock _message = DeskUi.T("", 11, null, DeskUi.Yellow);
    private readonly Button _roll, _menu;
    private readonly DockPanel _layout = new();
    private readonly StackPanel _body = new();
    private readonly ScrollViewer _scroll;
    private readonly Thumb _grip;
    private readonly System.Windows.Shapes.Path _gripMark;
    private readonly Dictionary<string, ShelfFolder> _listings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _reads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DeskShelfWatch> _watches = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<(string Target, bool? Folder, bool OnlineOnly, ContentControl Picture)> _pending = new();
    private DispatcherTimer? _quiet;
    private ShelfScreen? _screen;
    private Rect _card;
    private NativePoint _press;
    private Rect _pressCard;
    private bool _pressed, _dragging, _resizing, _live, _closed, _inFront;
    /// <summary>The button the keyboard is on, or was on last.</summary>
    private Button? _focused;

    internal DeskShelfWindow(DeskShelfHost host, Shelf shelf)
    {
        MinimizeGuard.Watch(this, () =>
        {
            DeskGround.Attach(Handle);
            PlaceOnScreen();
        });
        _host = host;
        Shelf = shelf;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        Language = UiText.ContentLanguage;

        _roll = Ui.IconButton(new Grid(), (_, _) => _host.ToggleRoll(Shelf), null, 28, 26);
        _menu = Ui.IconButton(DeskUi.T("⋯", 16), (_, _) => OpenMenu(), null, 28, 26);
        MarkFocus(_roll);
        MarkFocus(_menu);
        var header = new DockPanel { Height = 30, Background = Brushes.Transparent };
        DockPanel.SetDock(_menu, Dock.Right);
        DockPanel.SetDock(_roll, Dock.Right);
        header.Children.Add(_menu);
        header.Children.Add(_roll);
        _name.Margin = new Thickness(6, 0, 6, 0);
        header.Children.Add(_name);
        _message.TextWrapping = TextWrapping.Wrap;
        _message.Height = MessageHeight - 6;
        _message.Margin = new Thickness(6, 2, 6, 4);
        _message.Visibility = Visibility.Collapsed;
        _scroll = new ScrollViewer
        {
            Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_message, Dock.Top);
        _layout.Children.Add(header);
        _layout.Children.Add(_message);
        _layout.Children.Add(_scroll);
        _face.Card.Child = _layout;
        _face.Root.Margin = new Thickness(Shadow);

        var canvas = new Grid { AllowDrop = true };
        // The buttons are white on glass in every theme: their hover fill is the desktop cards' own.
        canvas.Resources["SurfaceHover"] = DeskUi.InsetHover;
        canvas.Resources["SurfacePressed"] = DeskUi.Track;
        canvas.Children.Add(_face.Root);
        _grip = Grip(canvas, out _gripMark);
        canvas.DragOver += (_, e) =>
        {
            e.Effects = _host.DragOver(Shelf, Targets(e.Data), IntoFolder(e.OriginalSource), e.KeyStates, e.AllowedEffects);
            e.Handled = true;
        };
        canvas.Drop += (_, e) =>
        {
            e.Effects = _host.Drop(Shelf, Targets(e.Data), IntoFolder(e.OriginalSource), e.KeyStates, e.AllowedEffects);
            e.Handled = true;
        };
        Content = canvas;

        PreviewMouseLeftButtonDown += OnPress;
        PreviewMouseMove += OnMove;
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_dragging) e.Handled = true;
            EndDrag();
        };
        LostMouseCapture += (_, e) => { if (ReferenceEquals(e.OriginalSource, this) && _dragging) EndDrag(); };
        MouseRightButtonUp += (_, e) =>
        {
            if (HasOwnMenu(e.OriginalSource)) return;
            e.Handled = true;
            Menu().IsOpen = true;
        };
        // The glass was placed before the window had its handle: place it again once it is on screen.
        SourceInitialized += (_, _) => PlaceOnScreen();
    }

    internal Shelf Shelf { get; }
    internal nint Handle { get; private set; }
    internal bool ClosingByHost { get; set; }
    internal bool IsMoving => _dragging || _resizing;
    internal Func<string, bool, bool, ImageSource?> IconFor { get; set; } = Picture;
    internal Action<string> Launch { get; set; } = Start;
    internal IReadOnlyCollection<string> Watched => _watches.Keys;
    internal string WindowsDrive { get; set; } = Path.GetPathRoot(Environment.SystemDirectory)!;
    internal DeskShelfWatch WatchOf(string folder) => _watches[folder];
    internal bool InFront => _inFront;
    internal Action<Button> FocusStop { get; set; } =
        button => button.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(button));

    /// <summary>A folder view's watcher has something to tell.</summary>
    internal void FolderChanged(string folder)
    {
        if (!_watches.TryGetValue(folder, out var watch)) return;
        if (!watch.Failed)
        {
            Read(folder);
            return;
        }
        // It gave up (too many changes, or the folder or its disk went): a new one, which also reads.
        watch.Dispose();
        _watches.Remove(folder);
        Sync();
    }

    // ---- what it shows ---------------------------------------------------------------------------

    /// <summary>The shelf was changed (or the language): watch what is shown now, stand right and draw again.</summary>
    internal void ShelfChanged(bool reread)
    {
        if (reread) Forget();
        foreach (var gone in _listings.Keys.Except(Shelf.FolderViews, StringComparer.OrdinalIgnoreCase).ToList()) _listings.Remove(gone);
        Sync();
        PlaceOnScreen();
        Rebuild();
    }

    /// <summary>Everything from the disk again: a menu entry, or after files were copied in.</summary>
    internal void ReadAll()
    {
        Forget();
        _icons.Clear();
        Sync();
        Rebuild();
    }

    private void Forget()
    {
        foreach (var watch in _watches.Values) watch.Dispose();
        _watches.Clear();
    }

    /// <summary>Live: visible and somebody can see it. Only then, and unrolled, are the folders watched.</summary>
    internal void SetLive(bool live)
    {
        _live = live;
        Sync();
    }

    private void Sync()
    {
        IReadOnlyList<string> wanted = _live && !Shelf.Rolled && !_closed ? Shelf.FolderViews : [];
        foreach (var gone in _watches.Keys.Except(wanted, StringComparer.OrdinalIgnoreCase).ToList())
        {
            _watches[gone].Dispose();
            _watches.Remove(gone);
        }
        foreach (var folder in wanted.Where(folder => !_watches.ContainsKey(folder)).ToList())
        {
            _watches[folder] = new DeskShelfWatch(folder,
                () => Dispatcher.BeginInvoke(() => FolderChanged(folder)),
                () => SessionPause.Paused || FullScreen.AppInFront());
            Read(folder);
        }
    }

    /// <summary>Off the window thread: the folder may hold thousands of files. Only the newest answer counts.</summary>
    private void Read(string folder)
    {
        var number = _reads[folder] = _reads.GetValueOrDefault(folder) + 1;
        var rule = Shelf.Extensions.ToArray();
        Task.Run(() =>
        {
            var listing = DeskShelfRules.Read(folder, rule);
            Dispatcher.BeginInvoke(() => { if (_reads.GetValueOrDefault(folder) == number) Listed(folder, listing); });
        });
    }

    internal void Listed(string folder, ShelfFolder listing)
    {
        if (_closed || !Shelf.FolderViews.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;
        _listings[folder] = listing;
        Rebuild();
    }

    private void Rebuild()
    {
        // The tiles are made anew: a keyboard that is on one of them stays at that place.
        var at = _inFront && _focused is not null && _focused != _roll && _focused != _menu ? Stops().ToList().IndexOf(_focused) : -1;
        Draw();
        if (at < 0) return;
        var stops = Stops();
        FocusStop(stops[Math.Min(at, stops.Count - 1)]);
    }

    private void Draw()
    {
        Title = Shelf.Name;
        AutomationProperties.SetName(this, UiText.Get("DeskShelfTitle") + ": " + Shelf.Name);
        _layout.FlowDirection = UiText.Current.FlowDirection;
        Language = UiText.ContentLanguage;
        _name.Text = Shelf.Name;
        _roll.ToolTip = UiText.Get(Shelf.Rolled ? "DeskShelfUnroll" : "DeskShelfRollUp");
        AutomationProperties.SetName(_roll, (string)_roll.ToolTip);
        var chevron = DeskUi.Icon("IconChevronRight", 14);
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        chevron.RenderTransform = new RotateTransform(Shelf.Rolled ? 90 : -90);
        _roll.Content = chevron;
        _menu.ToolTip = UiText.Get("DeskShelfMenu");
        AutomationProperties.SetName(_menu, (string)_menu.ToolTip);
        _grip.ToolTip = UiText.Get("DeskResize");
        AutomationProperties.SetName(_grip, (string)_grip.ToolTip);
        _scroll.Visibility = _grip.Visibility = _gripMark.Visibility = Shelf.Rolled ? Visibility.Collapsed : Visibility.Visible;

        _body.Children.Clear();
        _pending.Clear();
        if (Shelf.Rolled) return;
        if (Shelf.Links.Count == 0 && Shelf.FolderViews.Count == 0) _body.Children.Add(Note("DeskShelfHint"));
        if (Shelf.Links.Count > 0)
        {
            var links = new WrapPanel();
            foreach (var link in Shelf.Links) links.Children.Add(LinkTile(link));
            _body.Children.Add(links);
        }
        foreach (var folder in Shelf.FolderViews) _body.Children.Add(View(folder));
        if (_pending.Count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, LoadSomeIcons);
    }

    private static TextBlock Note(string key) => Note(UiText.Get(key), true);

    private static TextBlock Note(string text, bool wrapped)
    {
        var note = DeskUi.T(text, 11.5, null, DeskUi.Secondary);
        note.TextWrapping = wrapped ? TextWrapping.Wrap : TextWrapping.NoWrap;
        note.Margin = new Thickness(6, 6, 6, 4);
        return note;
    }

    private Border View(string folder)
    {
        var name = Path.GetFileName(folder);
        if (name.Length == 0) name = folder;
        var open = Ui.IconButton(DeskUi.Icon("IconOpen", 12, DeskUi.Secondary), (_, _) => Open(folder),
            UiText.Get("FolderOpenExplorer"), 24, 22);
        MarkFocus(open);
        var title = new DockPanel { Margin = new Thickness(4, 0, 0, 2), ToolTip = folder };
        DockPanel.SetDock(open, Dock.Right);
        title.Children.Add(open);
        var icon = DeskUi.Icon("IconFolder", 13, DeskUi.Secondary);
        icon.Margin = new Thickness(0, 0, 6, 0);
        DockPanel.SetDock(icon, Dock.Left);
        title.Children.Add(icon);
        title.Children.Add(DeskUi.T(name, 12, FontWeights.SemiBold, DeskUi.Secondary));

        var content = new StackPanel();
        content.Children.Add(title);
        if (!_listings.TryGetValue(folder, out var listing)) content.Children.Add(Note("FolderLoading"));
        else if (listing.Missing) content.Children.Add(Note("DeskShelfMissing"));
        else
        {
            var tiles = new WrapPanel();
            foreach (var entry in listing.Entries) tiles.Children.Add(EntryTile(entry));
            content.Children.Add(tiles);
            if (listing.Entries.Count == 0) content.Children.Add(Note("DeskShelfEmptyView"));
            if (listing.More > 0) content.Children.Add(Note(UiText.Format("DeskShelfMore", listing.More), true));
        }
        var menu = NewMenu();
        menu.Items.Add(Entry("FolderOpenExplorer", () => Open(folder)));
        menu.Items.Add(Entry("DeskShelfRemoveView", () => _host.RemoveView(Shelf, folder)));
        return new Border
        {
            Child = content, Tag = new ViewTag(folder), ContextMenu = menu, CornerRadius = new CornerRadius(12),
            Background = DeskUi.Inset, Padding = new Thickness(4), Margin = new Thickness(0, 4, 0, 0)
        };
    }

    private Button LinkTile(ShelfLink link)
    {
        var button = Tile(link.Name.Length > 0 ? link.Name : link.Target, link.Target, null, false);
        var menu = NewMenu();
        menu.Items.Add(Entry("ShelfRemove", () => _host.RemoveLink(Shelf, link)));
        button.ContextMenu = menu;
        return button;
    }

    private Button EntryTile(ShelfEntry entry)
    {
        var name = entry.Folder ? entry.Name : Path.GetFileNameWithoutExtension(entry.Name);
        return Tile(name.Length > 0 ? name : entry.Name, entry.Path, entry.Folder, entry.OnlineOnly);
    }

    /// <summary><paramref name="folder"/> null: a shortcut, of which the disk is asked when its icon is loaded.</summary>
    private Button Tile(string name, string target, bool? folder, bool onlineOnly)
    {
        var web = target.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(target, UriKind.Absolute, out _);
        var picture = new ContentControl
        {
            Width = 36, Height = 36, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = DeskUi.Icon(web ? "IconGlobe" : folder == true ? "IconFolder" : "IconFile", 28, DeskUi.Secondary)
        };
        if (_icons.TryGetValue(target, out var known)) SetPicture(picture, known);
        else if (!web) _pending.Enqueue((target, folder, onlineOnly, picture));
        var label = DeskUi.T(name, 11);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.MaxWidth = TileWidth - 6;
        label.Margin = new Thickness(0, 4, 0, 0);
        var stack = new StackPanel();
        stack.Children.Add(picture);
        stack.Children.Add(label);
        var button = Ui.IconButton(stack, (_, _) => Open(target), null, TileWidth, TileHeight);
        button.ToolTip = target;
        AutomationProperties.SetName(button, name);
        MarkFocus(button);
        if (!InstalledApp.IsShellTarget(target)) AttachDragOut(button, target);
        return button;
    }

    private void LoadSomeIcons()
    {
        LoadIcons(8);
        if (_pending.Count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, LoadSomeIcons);
    }

    /// <summary>Shell icons are slow-ish: a few at a time. An online-only file is named as such, so that nothing fetches it.</summary>
    internal void LoadIcons(int count = int.MaxValue)
    {
        for (; count > 0 && _pending.TryDequeue(out var next); count--)
        {
            var (target, folder, onlineOnly, picture) = next;
            if (ShortcutPolicy.IsLocalFullPath(target) && !string.Equals(Path.GetPathRoot(target), WindowsDrive, StringComparison.OrdinalIgnoreCase))
            {
                // Another drive may be off, and asking it would hold the window: the icon goes by the name.
                (folder, onlineOnly) = (folder ?? false, true);
            }
            else if (folder is null && ShortcutPolicy.IsLocalFullPath(target))
            {
                onlineOnly = DeskShelfRules.OnlineOnly(target);
                folder = Directory.Exists(target);
            }
            var icon = IconFor(target, folder == true, onlineOnly);
            if (ShellHelper.IsStandIn(icon)) continue; // the shelf's own glyph stays, and the icon is asked for again
            SetPicture(picture, _icons[target] = icon);
        }
    }

    private static void SetPicture(ContentControl picture, ImageSource? source)
    {
        if (source is not null) picture.Content = new Image { Source = source, Width = 36, Height = 36, Stretch = Stretch.Uniform };
    }

    private static ImageSource? Picture(string target, bool folder, bool onlineOnly)
    {
        if (InstalledApp.IsShellTarget(target)) return ApplicationIconProvider.GetForFile(target);
        if (!ShortcutPolicy.IsLocalFullPath(target)) return null;
        if (onlineOnly) return folder ? null : ApplicationIconProvider.GetForKind(target);
        return ApplicationIconProvider.GetForFile(target);
    }

    /// <summary>Every click that opens something comes here: nothing starts that a dock would not start.</summary>
    internal void Open(string target)
    {
        var local = ShortcutPolicy.IsLocalFullPath(target);
        var web = Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
        if (!ShortcutPolicy.Allowed(target) || !(local || web || InstalledApp.IsShellTarget(target))) Tell(UiText.Get("DeskShelfNotOpened"));
        else if (local && !File.Exists(target) && !Directory.Exists(target)) Tell(UiText.Get("DeskShelfLinkMissing"));
        else Launch(target);
    }

    private static void Start(string target)
    {
        try
        {
            if (InstalledApp.IsShellTarget(target)) InstalledApp.LaunchShellTarget(target);
            else Ui.Open(target);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Write("Desktop shelf: " + ex.GetType().Name);
        }
    }

    /// <summary>A short message on the shelf itself (there is no other place that works with both docks).</summary>
    internal void Tell(string text)
    {
        _message.Text = text;
        _message.Visibility = Visibility.Visible;
        PlaceOnScreen();
        ScreenReader.Announce(_message, text, polite: true);
        if (_quiet is null)
        {
            _quiet = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(8) };
            _quiet.Tick += (_, _) =>
            {
                _quiet.Stop();
                _message.Visibility = Visibility.Collapsed;
                PlaceOnScreen();
            };
        }
        _quiet.Stop();
        _quiet.Start();
    }

    // ---- the keyboard ----------------------------------------------------------------------------

    /// <summary>In front of the apps, for the keyboard, until the focus goes elsewhere.</summary>
    internal void ComeForward()
    {
        _inFront = true;
        if (Handle != 0) DeskGround.Detach(Handle);
        Topmost = true;
    }

    /// <summary>Part of the desktop again.</summary>
    internal void StepBack()
    {
        if (!_inFront) return;
        _inFront = false;
        _focused = null;
        if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
        Topmost = false;
        if (Handle != 0) DeskGround.Sink(Handle);
    }

    internal void TakeKeyboard(bool last)
    {
        if (Handle != 0) SetForegroundWindow(Handle);
        var stops = Stops();
        FocusStop(stops[last ? ^1 : 0]);
    }

    /// <summary>Where the keyboard goes, in order: the tiles and the folder views, then roll-up and the shelf's menu.</summary>
    internal IReadOnlyList<Button> Stops() => [.. Buttons(_body), _roll, _menu];

    private static IEnumerable<Button> Buttons(DependencyObject node)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is Button button) yield return button;
            else
                foreach (var deeper in Buttons(child)) yield return deeper;
        }
    }

    /// <summary>A key of a shelf in front; returns whether it was taken. Enter, Space and the menu key stay the button's own.</summary>
    internal bool OnKey(Key key, bool shift, object? focused)
    {
        if (!_inFront) return false;
        if (key == Key.Escape)
        {
            _host.LeaveKeyboard();
            return true;
        }
        var stops = Stops().ToList();
        if (key is Key.Home or Key.End)
        {
            FocusStop(stops[key == Key.Home ? 0 : stops.Count - 1]);
            return true;
        }
        var forward = UiText.Current.FlowDirection == FlowDirection.RightToLeft ? Key.Left : Key.Right;
        var step = key == Key.Tab ? shift ? -1 : 1
            : key == Key.Down || key == forward ? 1
            : key is Key.Up or Key.Left or Key.Right ? -1 : 0;
        if (step == 0) return false;
        var at = focused is Button current ? stops.IndexOf(current) : -1;
        var next = at < 0 ? 0 : at + step;
        if (next < 0 || next >= stops.Count) _host.MoveKeyboard(this, step);
        else FocusStop(stops[next]);
        return true;
    }

    /// <summary>A filled button where the keyboard is: the style of these buttons draws no focus ring.</summary>
    private void MarkFocus(Button button)
    {
        button.GotKeyboardFocus += (_, _) =>
        {
            _focused = button;
            // Only for the keyboard: a click on the desktop leaves no box behind.
            if (_inFront) button.Background = FocusFill;
        };
        button.LostKeyboardFocus += (_, _) => button.ClearValue(Control.BackgroundProperty);
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (OnKey(e.Key, (Keyboard.Modifiers & ModifierKeys.Shift) != 0, e.OriginalSource)) e.Handled = true;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_inFront) _host.FocusLost();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Alt+F4 with the keyboard on a shelf gives the keyboard back; it does not close the shelf.
        if (!ClosingByHost && _inFront)
        {
            e.Cancel = true;
            _host.LeaveKeyboard();
        }
        base.OnClosing(e);
    }

    // ---- menus -----------------------------------------------------------------------------------

    private void OpenMenu()
    {
        var menu = Menu();
        // Opened with the keyboard it belongs under its button, not where the mouse happens to be.
        if (_inFront)
        {
            menu.PlacementTarget = _menu;
            menu.Placement = PlacementMode.Bottom;
        }
        menu.IsOpen = true;
    }

    private ContextMenu NewMenu() => new() { FlowDirection = UiText.Current.FlowDirection };

    private static MenuItem Entry(string key, Action click, string? icon = null)
    {
        var item = new MenuItem { Header = UiText.Get(key) };
        if (icon is not null && Application.Current.TryFindResource(icon) is Geometry geometry) item.Icon = geometry;
        item.Click += (_, _) => click();
        return item;
    }

    private ContextMenu Menu()
    {
        var menu = NewMenu();
        menu.PlacementTarget = this;
        menu.Placement = PlacementMode.MousePoint;
        var title = new MenuItem { Header = Shelf.Name.Replace("_", "__"), IsEnabled = false };
        if (Application.Current.TryFindResource("MenuSectionHeading") is Style heading) title.Style = heading;
        menu.Items.Add(title);
        menu.Items.Add(Entry("DeskShelfAddFiles", ChooseFiles, "IconPlus"));
        menu.Items.Add(Entry("DeskShelfAddFolder", ChooseFolder, "IconFolder"));
        menu.Items.Add(Entry("DeskShelfRule", AskRule));
        menu.Items.Add(Entry("DeskShelfRename", AskName, "IconEdit"));
        menu.Items.Add(Entry(Shelf.Rolled ? "DeskShelfUnroll" : "DeskShelfRollUp", () => _host.ToggleRoll(Shelf)));
        menu.Items.Add(Entry("DeskShelfRefresh", ReadAll, "IconRefresh"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry("DeskShelfNew", _host.New));
        var remove = Entry("DeskShelfRemove", () => _host.Remove(Shelf), "IconTrash");
        if (Application.Current.TryFindResource("DestructiveMenuItem") is Style destructive) remove.Style = destructive;
        menu.Items.Add(remove);
        return menu;
    }

    private void ChooseFiles()
    {
        // A shortcut file stays itself; what it points to is not looked at.
        var picker = new Microsoft.Win32.OpenFileDialog { Multiselect = true, DereferenceLinks = false };
        if (picker.ShowDialog() == true) _host.Add(Shelf, picker.FileNames);
    }

    private void ChooseFolder()
    {
        var picker = new Microsoft.Win32.OpenFolderDialog();
        if (picker.ShowDialog() == true) _host.AddView(Shelf, picker.FolderName);
    }

    private void AskName()
    {
        if (Ask("DeskShelfRenameAsk", Shelf.Name) is { } name) _host.Rename(Shelf, name);
    }

    private void AskRule()
    {
        if (Ask("DeskShelfRuleAsk", string.Join(", ", Shelf.Extensions.Select(extension => extension[1..]))) is { } rule)
            _host.SetRule(Shelf, rule);
    }

    private static string? Ask(string key, string value) => GlassDialog.AskText(UiText.Get("DeskShelfTitle"), UiText.Get(key), value,
        UiText.Get("ClickOk"), UiText.Get("WifiCancel"));

    // ---- drag and drop ---------------------------------------------------------------------------

    /// <summary>What a drag carries: files, or one web address (from a browser's address bar or a link in a page).</summary>
    internal static IReadOnlyList<string> Targets(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is string[] files) return files;
        return data.GetData(DataFormats.UnicodeText) is string text && Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" ? [text.Trim()] : [];
    }

    /// <summary>The element a mouse or drag event came from, and everything around it, up to the window.</summary>
    private static IEnumerable<DependencyObject> Around(object source)
    {
        for (var node = source as DependencyObject; node is not null and not Window;
             node = (node is Visual ? VisualTreeHelper.GetParent(node) : null) ?? LogicalTreeHelper.GetParent(node))
            yield return node;
    }

    /// <summary>A shortcut and a folder view have a menu of their own, which the shelf's menu must leave to them.</summary>
    internal static bool HasOwnMenu(object source) => Around(source).Any(node => node is FrameworkElement { ContextMenu: not null });

    private static string? IntoFolder(object source) =>
        Around(source).OfType<FrameworkElement>().Select(element => element.Tag).OfType<ViewTag>().FirstOrDefault()?.Folder;

    /// <summary>What a drag out of a shelf offers: never a move.</summary>
    internal static (DataObject Data, DragDropEffects Effects) DragOut(string target)
    {
        var data = new DataObject();
        if (ShortcutPolicy.IsLocalFullPath(target)) data.SetData(DataFormats.FileDrop, new[] { target });
        else data.SetData(DataFormats.UnicodeText, target);
        return (data, DragDropEffects.Copy | DragDropEffects.Link);
    }

    private static void AttachDragOut(FrameworkElement element, string target)
    {
        Point? start = null;
        element.PreviewMouseLeftButtonDown += (_, e) => start = e.GetPosition(element);
        element.PreviewMouseMove += (_, e) =>
        {
            if (start is not { } origin || e.LeftButton != MouseButtonState.Pressed) return;
            var position = e.GetPosition(element);
            if (Math.Abs(position.X - origin.X) < 6 && Math.Abs(position.Y - origin.Y) < 6) return;
            start = null;
            var (data, effects) = DragOut(target);
            DragDrop.DoDragDrop(element, data, effects);
        };
        element.PreviewMouseLeftButtonUp += (_, _) => start = null;
    }

    // ---- place, move and size ----------------------------------------------------------------------

    /// <summary>Stands the shelf on its display (or the primary one while that is away), whole and inside the work area.</summary>
    internal void PlaceOnScreen()
    {
        double? rolled = Shelf.Rolled ? RolledHeight + (_message.Visibility == Visibility.Visible ? MessageHeight : 0) : null;
        if (DeskShelfStore.Place(Shelf, _host.Screens, rolled) is not { } at)
        {
            // No display is known (none connected): keep a size, so that the window is right once one is back.
            var place = Shelf.Places.Values.FirstOrDefault();
            SizeCard(place?.Width ?? 320, rolled ?? place?.Height ?? 240);
            return;
        }
        _screen = at.Screen;
        SetPixels(at.Pixels, at.Screen.Scale);
    }

    private void SizeCard(double width, double height)
    {
        _face.SetSize(new Size(width, height), new Thickness(10), bare: false);
        Width = width + 2 * Shadow;
        Height = height + 2 * Shadow;
    }

    private void SetPixels(Rect card, double scale)
    {
        _card = card;
        SizeCard(card.Width / scale, card.Height / scale);
        var system = DeskWidgetWindow.SystemScale;
        _face.Place(new Rect(card.X / system, card.Y / system, card.Width / system, card.Height / system));
        if (Handle == 0) return;
        var pad = Math.Round(Shadow * scale);
        SetWindowPos(Handle, 0, (int)(card.X - pad), (int)(card.Y - pad), (int)(card.Width + 2 * pad), (int)(card.Height + 2 * pad),
            0x0014 /* no z-order, no activation */);
    }

    internal void RefreshGlass()
    {
        _face.Apply();
        PlaceOnScreen();
    }

    private Thumb Grip(Grid canvas, out System.Windows.Shapes.Path mark)
    {
        var hitTarget = new FrameworkElementFactory(typeof(Border));
        hitTarget.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var grip = new Thumb
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, Shadow + 2, Shadow + 2), Width = 18, Height = 18, Cursor = Cursors.SizeNWSE,
            Template = new ControlTemplate(typeof(Thumb)) { VisualTree = hitTarget }
        };
        mark = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0,7 L 7,0 M 4,7 L 7,4"), Stroke = DeskUi.Secondary, StrokeThickness = 1.3, IsHitTestVisible = false,
            Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, Shadow + 7, Shadow + 7)
        };
        canvas.Children.Add(grip);
        canvas.Children.Add(mark);
        NativePoint from = default;
        Rect card = default;
        grip.DragStarted += (_, _) =>
        {
            if (_screen is null || !GetCursorPos(out from)) { grip.CancelDrag(); return; }
            _resizing = true;
            card = _card;
        };
        grip.DragDelta += (_, _) =>
        {
            if (!_resizing || _screen is not { } screen || !GetCursorPos(out var cursor)) return;
            SetPixels(new Rect(card.X, card.Y,
                Math.Clamp(card.Width + cursor.X - from.X, DeskShelfStore.MinWidth * screen.Scale, DeskShelfStore.MaxSide * screen.Scale),
                Math.Clamp(card.Height + cursor.Y - from.Y, DeskShelfStore.MinHeight * screen.Scale, DeskShelfStore.MaxSide * screen.Scale)),
                screen.Scale);
        };
        grip.DragCompleted += (_, _) =>
        {
            if (!_resizing) return;
            _resizing = false;
            Settle(_card);
        };
        return grip;
    }

    /// <summary>The person let go: remember the place for the display the shelf is on now.</summary>
    internal void Settle(Rect card)
    {
        if (_screen is not { } from) return;
        var centre = new Point(card.X + card.Width / 2, card.Y + card.Height / 2);
        var screen = _host.Screens.FirstOrDefault(s => s.Work.Contains(centre)) ?? from;
        // A rolled shelf keeps its full height; a size is kept in DIPs, so another scaling does not change it.
        var height = Shelf.Rolled ? DeskShelfStore.Shown(Shelf, from).Height : card.Height / from.Scale;
        DeskShelfStore.Moved(Shelf, screen, new Rect(card.X, card.Y, card.Width / from.Scale * screen.Scale, height * screen.Scale),
            _host.Screens);
        _host.Save();
        PlaceOnScreen();
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        if (Around(e.OriginalSource).Any(node => node is ButtonBase or Thumb or ScrollBar) || !GetCursorPos(out _press)) return;
        _pressCard = _card;
        _pressed = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || _screen is not { } screen) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag();
            return;
        }
        if (!GetCursorPos(out var cursor)) return;
        var (dx, dy) = (cursor.X - _press.X, cursor.Y - _press.Y);
        if (!_dragging)
        {
            if (Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
            _dragging = true;
            CaptureMouse();
            Opacity = 0.88;
        }
        SetPixels(new Rect(_pressCard.X + dx, _pressCard.Y + dy, _pressCard.Width, _pressCard.Height), screen.Scale);
    }

    private void EndDrag()
    {
        var moved = _dragging;
        _pressed = _dragging = false;
        if (!moved) return;
        ReleaseMouseCapture();
        Opacity = 1;
        var others = _host.Windows.Where(window => window != this && window.IsVisible).Select(window => window._card);
        Settle(new Rect(DeskWidgetManager.Snap(_card, others, _screen?.Scale ?? 1), _card.Size));
    }

    // ---- the window itself -------------------------------------------------------------------------

    protected override void OnSourceInitialized(EventArgs e)
    {
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            Handle = source.Handle;
            DeskGround.Stand(source, () => false, () => _inFront);
            DeskGround.Attach(Handle);
            var taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            source.AddHook((nint _, int message, nint _, nint _, ref bool handled) =>
            {
                // Explorer came back: onto its new desktop.
                if (message == taskbarCreated) Dispatcher.BeginInvoke(() => DeskGround.Attach(Handle));
                return 0;
            });
        }
        base.OnSourceInitialized(e);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (!IsMoving && !_closed) PlaceOnScreen(); });
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _quiet?.Stop();
        _pending.Clear();
        Forget();
        base.OnClosed(e);
        if (!ClosingByHost) _host.WindowLost(this);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
}
