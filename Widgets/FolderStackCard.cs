using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Files;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

/// <summary>
/// A pinned folder opened as a grid card above its dock icon: its items as icons (read off the UI thread), a name/date sort,
/// folders to step into, drag out to other apps and drop in to move or copy as Explorer does.
/// </summary>
internal sealed class FolderStackCard
{
    private const int Limit = 300;
    private readonly WidgetPopup _popup;
    private readonly FrameworkElement _anchor;
    private readonly string _root;
    private readonly Func<FolderStackSetting> _setting;
    private readonly Action<string> _sortChanged;
    private string _current;
    private int _build;

    public FolderStackCard(FrameworkElement anchor, string folder, Func<FolderStackSetting> setting, Action<string> sortChanged)
    {
        _anchor = anchor;
        _root = _current = folder;
        _setting = setting;
        _sortChanged = sortChanged;
        _popup = new WidgetPopup(anchor);
        _popup.Closed += (_, _) => _build++;
    }

    public bool IsOpen => _popup.IsOpen;
    public FrameworkElement Anchor => _anchor;
    public void Close() => _popup.Close();

    public void Toggle()
    {
        if (!_popup.IsOpen)
        {
            _current = _root;
            Build();
        }
        _popup.Toggle();
    }

    private static string DisplayName(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\'));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private void Build()
    {
        var build = ++_build;
        var byName = _setting().Sort == FolderStacks.ByName;
        var root = new StackPanel { AllowDrop = true, Background = System.Windows.Media.Brushes.Transparent };
        var sort = Ui.IconButton(Ui.Icon(byName ? "IconSortName" : "IconCalendar", 13), (_, _) =>
        {
            _sortChanged(byName ? FolderStacks.ByDate : FolderStacks.ByName);
            Build();
        }, UiText.Get(byName ? "FolderSortedByName" : "FolderSortedByDate"));
        var header = Ui.Header("", () => _popup.Close(), sort,
            Ui.IconButton(Ui.Icon("IconOpen", 13), (_, _) => { _popup.Close(); Ui.Open(_current); }, UiText.Get("FolderOpenExplorer")));
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        if (!string.Equals(_current, _root, StringComparison.OrdinalIgnoreCase))
        {
            var back = Ui.IconButton(Ui.Icon("IconChevronLeft", 13), (_, _) => Navigate(Path.GetDirectoryName(_current.TrimEnd('\\')) ?? _root), UiText.Get("FolderBack"));
            back.Margin = new Thickness(-4, 0, 4, 0);
            title.Children.Add(back);
        }
        title.Children.Add(Ui.Text(DisplayName(_current), 13, FontWeights.SemiBold));
        header.Children.RemoveAt(header.Children.Count - 1);
        header.Children.Add(title);
        root.Children.Add(header);
        var body = new StackPanel();
        body.Children.Add(Ui.Text(UiText.Get("FolderLoading"), 12, brushKey: "TextSecondary"));
        root.Children.Add(body);
        root.DragOver += (_, e) => OnDragOver(e);
        root.Drop += OnDrop;
        _popup.SetContent(root, 510);
        _ = Fill(body, build, byName);
    }

    /// <summary>Reads the folder off the UI thread (a big or network folder can take seconds), then fills the card if it is still the one shown.</summary>
    private async Task Fill(StackPanel body, int build, bool byName)
    {
        var folder = _current;
        var entries = await Task.Run(() => FolderWidget.ReadEntries(folder, byName, Limit));
        if (build != _build || !_popup.IsOpen) return;
        body.Children.Clear();
        if (entries.Count == 0)
        {
            var empty = Ui.Text(UiText.Get("FolderEmpty"), 12, brushKey: "TextSecondary");
            empty.Margin = new Thickness(4, 10, 0, 16);
            body.Children.Add(empty);
            return;
        }
        var grid = new WrapPanel { Width = 480, Margin = new Thickness(-2, 0, -2, 0) };
        var pending = new List<(Border Host, string Path)>();
        foreach (var entry in entries)
        {
            var (cell, iconHost) = FolderWidget.Cell(entry, activated =>
            {
                if (activated is DirectoryInfo) Navigate(activated.FullName);
                else
                {
                    _popup.Close();
                    Ui.Open(activated.FullName);
                }
            });
            grid.Children.Add(cell);
            pending.Add((iconHost, entry.FullName));
        }
        body.Children.Add(Ui.FadingScroller(grid, 360));
        if (entries.Count >= Limit)
        {
            var more = Ui.Text(UiText.Format("FolderStackMore", Limit), 11, brushKey: "TextSecondary");
            more.Margin = new Thickness(4, 6, 0, 0);
            body.Children.Add(more);
        }
        FolderWidget.LoadIcons(_anchor.Dispatcher, pending, () => build == _build);
    }

    private void Navigate(string folder)
    {
        if (!Directory.Exists(folder)) return;
        _current = folder;
        Build();
    }

    private static string[] Dropped(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];

    private FolderStacks.DropAction Action(DragEventArgs e) => ActionFor(Dropped(e), _current, e.KeyStates, e.AllowedEffects);

    internal static FolderStacks.DropAction ActionFor(IReadOnlyList<string> files, string folder, DragDropKeyStates keys, DragDropEffects allowed) =>
        FolderStacks.Within(FolderStacks.Drop(files, folder, (keys & DragDropKeyStates.ControlKey) != 0,
            (keys & DragDropKeyStates.ShiftKey) != 0), allowed);

    private void OnDragOver(DragEventArgs e)
    {
        e.Effects = Action(e) switch { FolderStacks.DropAction.Copy => DragDropEffects.Copy, FolderStacks.DropAction.Move => DragDropEffects.Move, _ => DragDropEffects.None };
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var files = Dropped(e);
        var action = Action(e);
        if (action == FolderStacks.DropAction.None) return;
        var target = _current;
        try
        {
            // Windows' own copy engine: its conflict questions, its progress and its undo, on a worker thread.
            var done = action == FolderStacks.DropAction.Move ? await FileOperations.MoveAsync(files, target, 0) : await FileOperations.CopyAsync(files, target, 0);
            if (!done) Ui.ShowHud("IconFolder", UiText.Get("FolderStackDropFailed"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Write($"Folder stack drop: {ex.Message}");
            Ui.ShowHud("IconFolder", UiText.Get("FolderStackDropFailed"));
        }
        if (_popup.IsOpen && string.Equals(_current, target, StringComparison.OrdinalIgnoreCase)) Build();
    }
}
