using System.IO;
using System.Windows;
using System.Windows.Threading;
using Dockhaven.Files;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Services.Widgets;

namespace Dockhaven.DesktopWidgets;

/// <summary>
/// The desktop shelves of both docks: their layout, their windows, and what a drop or a menu entry does. While the feature is
/// off nothing is read, subscribed or made. It never moves, renames or deletes a file on its own: a drop into a folder view is
/// a question first.
/// </summary>
internal sealed class DeskShelfHost : IDisposable
{
    private readonly string _path;
    private readonly Func<IReadOnlyList<ShelfScreen>> _screens;
    private readonly bool _showWindows;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly List<DeskShelfWindow> _windows = [];
    private ShelfLayout? _layout;
    private DispatcherTimer? _save, _recreate, _wallpaper;
    private int _glassVersion = -1;
    private bool _hidden, _dirty;

    internal DeskShelfHost(string? path = null, Func<IReadOnlyList<ShelfScreen>>? screens = null, bool windows = true)
    {
        _path = path ?? Path.Combine(Dockhaven.App.DataDirectory, "desktop-shelves.json");
        _screens = screens ?? ConnectedScreens;
        _showWindows = windows;
        Later = action => _dispatcher.BeginInvoke(action);
        Tell = (shelf, text) => _windows.FirstOrDefault(window => window.Shelf == shelf)?.Tell(text);
    }

    // The questions, the file engine and the messages: replaced in tests.
    internal Action<Action> Later { get; set; }
    internal Func<bool, IReadOnlyList<string>, string, bool> AskTransfer { get; set; } = Question;
    internal Func<IReadOnlyList<string>, string, bool, Task<bool>> Transfer { get; set; } =
        (files, folder, move) => move ? FileOperations.MoveAsync(files, folder, 0) : FileOperations.CopyAsync(files, folder, 0);
    internal Func<Shelf, bool> AskRemove { get; set; } = shelf => GlassDialog.Confirm(UiText.Get("DeskShelfTitle"),
        UiText.Format("DeskShelfRemoveAsk", shelf.Name), UiText.Get("DeskShelfRemoveYes"), UiText.Get("WifiCancel"));
    internal Action<Shelf, string> Tell { get; set; }

    internal IReadOnlyList<Shelf> Shelves => _layout?.Shelves ?? (IReadOnlyList<Shelf>)[];
    internal IReadOnlyList<ShelfScreen> Screens { get; private set; } = [];
    internal IEnumerable<DeskShelfWindow> Windows => _windows;

    internal void Apply(DeskShelvesSettings? settings)
    {
        if (settings?.Enabled == true) Start();
        else Stop();
    }

    private void Start()
    {
        if (_layout is not null) return;
        var first = !File.Exists(_path);
        _layout = DeskShelfStore.Load(_path);
        Screens = _screens();
        if (_showWindows)
        {
            WallpaperGlass.Refresh();
            _glassVersion = WallpaperGlass.Version;
            SessionPause.Changed += OnPause;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            Services.WallpaperGallery.Applied += OnWallpaperChosen;
            UiText.Current.PropertyChanged += OnLanguageChanged;
            foreach (var shelf in _layout.Shelves) Open(shelf);
        }
        // Once, so that the feature shows itself. A shelf that was removed, or a layout that could not be read, brings none back.
        if (first) New();
    }

    private void Stop()
    {
        if (_layout is null) return;
        if (_showWindows)
        {
            SessionPause.Changed -= OnPause;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            Services.WallpaperGallery.Applied -= OnWallpaperChosen;
            UiText.Current.PropertyChanged -= OnLanguageChanged;
        }
        _recreate?.Stop();
        _wallpaper?.Stop();
        foreach (var window in _windows.ToList()) Close(window);
        Flush();
        _layout = null;
    }

    public void Dispose() => Stop();

    // ---- what the menus do -------------------------------------------------------------------

    internal void New()
    {
        if (_layout is null || _layout.Shelves.Count >= DeskShelfStore.MaxShelves) return;
        var shelf = new Shelf { Name = UiText.Get("DeskShelfDefaultName") };
        if (Screens.FirstOrDefault(screen => screen.Primary) is { } screen)
        {
            shelf.Display = screen.Key;
            shelf.Places[screen.Key] = DeskShelfStore.FreeSpot(_layout, screen);
        }
        _layout.Shelves.Add(shelf);
        if (_showWindows) Open(shelf);
        Save();
    }

    internal void Rename(Shelf shelf, string? typed)
    {
        var name = DeskShelfStore.CleanName(typed).Trim();
        if (name.Length == 0) return;
        shelf.Name = name;
        Changed(shelf);
    }

    /// <summary>Forgets the shelf, its shortcuts and its folder views, after asking. No file is touched.</summary>
    internal void Remove(Shelf shelf)
    {
        // Asked in a dialog, during which the feature can be switched off: the layout is looked at again afterwards.
        if (_layout is null || !AskRemove(shelf) || _layout?.Shelves.Remove(shelf) != true) return;
        if (_windows.FirstOrDefault(window => window.Shelf == shelf) is { } window) Close(window);
        Save();
    }

    internal void RemoveLink(Shelf shelf, ShelfLink link)
    {
        shelf.Links.Remove(link);
        Changed(shelf);
    }

    internal void AddView(Shelf shelf, string folder)
    {
        if (!ShortcutPolicy.IsLocalFullPath(folder))
        {
            Tell(shelf, UiText.Get("DeskShelfNoNetwork"));
            return;
        }
        folder = Path.TrimEndingDirectorySeparator(folder);
        if (shelf.FolderViews.Count >= DeskShelfStore.MaxViews || shelf.FolderViews.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;
        shelf.FolderViews.Add(folder);
        Changed(shelf);
    }

    internal void RemoveView(Shelf shelf, string folder)
    {
        shelf.FolderViews.Remove(folder);
        Changed(shelf);
    }

    internal void SetRule(Shelf shelf, string? typed)
    {
        shelf.Extensions = DeskShelfRules.Extensions((typed ?? "").Split([' ', ',', ';', '،'], StringSplitOptions.RemoveEmptyEntries));
        Changed(shelf, reread: true);
    }

    internal void ToggleRoll(Shelf shelf)
    {
        shelf.Rolled = !shelf.Rolled;
        Changed(shelf);
    }

    /// <summary>Shortcuts chosen in a file dialog: the same rules as a drop on the shelf.</summary>
    internal void Add(Shelf shelf, IReadOnlyList<string> targets) =>
        Drop(shelf, targets, null, DragDropKeyStates.None, DragDropEffects.All | DragDropEffects.Link);

    // ---- drag and drop -------------------------------------------------------------------------

    private static ShelfDrop Judge(Shelf shelf, IReadOnlyList<string> dropped, string? into, DragDropKeyStates keys, DragDropEffects allowed) =>
        DeskShelfRules.Drop(shelf.Links, dropped, into, keys.HasFlag(DragDropKeyStates.ControlKey), keys.HasFlag(DragDropKeyStates.ShiftKey), allowed);

    internal DragDropEffects DragOver(Shelf shelf, IReadOnlyList<string> dropped, string? into, DragDropKeyStates keys, DragDropEffects allowed) =>
        DeskShelfRules.Answer(Judge(shelf, dropped, into, keys, allowed).Kind, allowed);

    /// <summary>
    /// A drop on the shelf itself adds shortcuts. A drop into a folder view only asks, after this has returned to the program
    /// the files came from; a yes copies or moves them with Windows' own file engine.
    /// </summary>
    internal DragDropEffects Drop(Shelf shelf, IReadOnlyList<string> dropped, string? into, DragDropKeyStates keys, DragDropEffects allowed)
    {
        var drop = Judge(shelf, dropped, into, keys, allowed);
        if (drop.Kind == ShelfDropKind.Link)
        {
            shelf.Links.AddRange(drop.Links.Take(DeskShelfStore.MaxLinks - shelf.Links.Count));
            Changed(shelf);
        }
        else if (drop.Kind != ShelfDropKind.Nothing)
            Later(() => AskThenTransfer(shelf, drop.Files, into!, drop.Kind == ShelfDropKind.AskMove));
        if (drop.Refused.Count > 0)
        {
            var names = string.Join(", ", drop.Refused.Take(3).Select(Path.GetFileName));
            Later(() => Tell(shelf, UiText.Format("DeskShelfNotAdded", names)));
        }
        return DeskShelfRules.Answer(drop.Kind, allowed);
    }

    private async void AskThenTransfer(Shelf shelf, IReadOnlyList<string> files, string folder, bool move)
    {
        // Before the question and after it: Windows' file engine would make a folder that is gone anew.
        if (!Directory.Exists(folder))
        {
            Tell(shelf, UiText.Get("DeskShelfMissing"));
            return;
        }
        try
        {
            if (!AskTransfer(move, files, folder)) return;
            if (!Directory.Exists(folder))
            {
                Tell(shelf, UiText.Get("DeskShelfMissing"));
                return;
            }
            if (!await Transfer(files, folder, move)) Tell(shelf, UiText.Get("FolderStackDropFailed"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Write($"Desktop shelf drop: {ex.GetType().Name} 0x{ex.HResult:X8}");
            Tell(shelf, UiText.Get("FolderStackDropFailed"));
        }
        // A folder that is not watched (a disk that can be unplugged) shows what arrived only when it is read again.
        _windows.FirstOrDefault(window => window.Shelf == shelf)?.ReadAll();
    }

    /// <summary>"No" is the default. The first names are shown, and the folder they go to.</summary>
    private static bool Question(bool move, IReadOnlyList<string> files, string folder)
    {
        var names = string.Join("\n", files.Take(5).Select(file => Path.GetFileName(Path.TrimEndingDirectorySeparator(file))));
        if (files.Count > 5) names += "\n…";
        return GlassDialog.ConfirmCommand(UiText.Get("DeskShelfTitle"),
            UiText.Format(move ? "DeskShelfMoveAsk" : "DeskShelfCopyAsk", files.Count) + "\n\n" + names, folder,
            UiText.Get(move ? "DeskShelfMove" : "DeskShelfCopy"), UiText.Get("WifiCancel"));
    }

    // ---- windows, saving and what changes around them -------------------------------------------

    private void Changed(Shelf shelf, bool reread = false)
    {
        _windows.FirstOrDefault(window => window.Shelf == shelf)?.ShelfChanged(reread);
        Save();
    }

    private void Open(Shelf shelf)
    {
        var window = new DeskShelfWindow(this, shelf);
        _windows.Add(window);
        window.PlaceOnScreen();
        if (_hidden) return;
        window.Show();
        window.PlaceOnScreen();
        window.SetLive(!SessionPause.Paused);
    }

    private void Close(DeskShelfWindow window)
    {
        _windows.Remove(window);
        window.ClosingByHost = true;
        window.Close();
    }

    /// <summary>The system closed a shelf's window (Explorer restarted and took its owner along): open it again in a moment.</summary>
    internal void WindowLost(DeskShelfWindow window)
    {
        _windows.Remove(window);
        if (_layout is null || _dispatcher.HasShutdownStarted) return;
        if (_recreate is null)
        {
            _recreate = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            _recreate.Tick += (_, _) =>
            {
                _recreate.Stop();
                foreach (var shelf in Shelves.Where(shelf => _windows.All(w => w.Shelf != shelf)).ToList()) Open(shelf);
            };
        }
        _recreate.Stop();
        _recreate.Start();
    }

    /// <summary>The desktop shows its folders: the shelves step away, as the widgets do.</summary>
    internal void SetHidden(bool hidden)
    {
        if (_hidden == hidden) return;
        _hidden = hidden;
        foreach (var window in _windows)
        {
            if (hidden)
            {
                window.SetLive(false);
                window.Hide();
            }
            else
            {
                window.Show();
                window.PlaceOnScreen();
                window.SetLive(!SessionPause.Paused);
            }
        }
    }

    internal void Save()
    {
        _dirty = true;
        if (!_showWindows) return;
        if (_save is null)
        {
            _save = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
            _save.Tick += (_, _) => Flush();
        }
        _save.Stop();
        _save.Start();
    }

    internal void Flush()
    {
        _save?.Stop();
        if (!_dirty || _layout is null) return;
        _dirty = false;
        DeskShelfStore.Save(_layout, _path);
    }

    private void OnPause() => _dispatcher.BeginInvoke(() =>
    {
        foreach (var window in _windows) window.SetLive(!_hidden && !SessionPause.Paused);
    });

    private void OnDisplaysChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(DispatcherPriority.Loaded, Rearrange);

    internal void Rearrange()
    {
        if (_layout is null) return;
        Screens = _screens();
        foreach (var window in _windows.Where(window => !window.IsMoving)) window.PlaceOnScreen();
    }

    private void OnPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        // Also the work area: a taskbar or a bar that moved.
        if (e.Category == Microsoft.Win32.UserPreferenceCategory.Desktop) OnWallpaperChosen();
    }

    private void OnWallpaperChosen() => _dispatcher.BeginInvoke(() =>
    {
        if (_layout is null) return;
        if (_wallpaper is null)
        {
            // Windows writes the new wallpaper file a moment after it says the desktop changed.
            _wallpaper = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(1.5) };
            _wallpaper.Tick += (_, _) =>
            {
                _wallpaper.Stop();
                Rearrange();
                WallpaperGlass.Refresh();
                if (WallpaperGlass.Version == _glassVersion) return;
                _glassVersion = WallpaperGlass.Version;
                foreach (var window in _windows) window.RefreshGlass();
            };
        }
        _wallpaper.Stop();
        _wallpaper.Start();
    });

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        foreach (var window in _windows) window.ShelfChanged(false);
    });

    /// <summary>The connected displays; one Windows cannot tell apart is known by its device name.</summary>
    private static IReadOnlyList<ShelfScreen> ConnectedScreens()
    {
        var devices = Displays.Read().ToDictionary(display => display.Handle);
        var screens = new List<ShelfScreen>();
        foreach (var connected in DisplayIdentity.Connected())
        {
            if (!devices.TryGetValue(connected.Handle, out var display) || !Displays.TryGetAreas(connected.Handle, out _, out var work)) continue;
            screens.Add(new ShelfScreen(connected.Key ?? display.Id, new Rect(work.X, work.Y, work.Width, work.Height),
                Math.Max(96, Displays.MonitorDpi(display, 0)) / 96d, connected.Primary));
        }
        return screens;
    }
}
