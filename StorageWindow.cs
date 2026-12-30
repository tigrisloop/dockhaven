using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using Dockhaven.Files;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// Storage: the largest folders, old downloads, old temporary files and the Recycle Bin. Nothing is read until "Scan", nothing
/// is ticked beforehand, and files only ever go to the Recycle Bin, after a question. No window: nothing runs.
/// </summary>
internal sealed class StorageWindow : Window
{
    private static readonly TimeSpan DownloadAge = TimeSpan.FromDays(90), TempAge = TimeSpan.FromDays(1);
    private static StorageWindow? _open;

    // Windows: replaced in tests.
    internal Func<string, string, bool> Ask;
    internal Func<IReadOnlyList<string>, Task<bool>> ToBin;
    internal Func<string, bool> HasBin = StorageScan.HasRecycleBin;
    internal Func<(long Bytes, long Items)?> QueryBin = () => StorageScan.QueryBin();
    internal Func<Task> Empty;

    private readonly Button _scan, _back, _choose, _emptyButton;
    private readonly TextBlock _status = Note(""), _folderPath = Note(""), _folderNote = Note(""), _binSize = Note("");
    private readonly ListBox _folders = List();
    private readonly TabControl _tabs = new() { TabStripPlacement = Dock.Left };
    private readonly Cleanup _downloads, _temp;
    private readonly Stack<string> _history = new();
    private readonly string _profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private string _folder;
    private (long Bytes, long Items)? _bin;
    private CancellationTokenSource? _cancel;
    private bool _busy;

    internal static void Open()
    {
        if (_open is null)
        {
            _open = new StorageWindow();
            _open.Closed += (_, _) => _open = null;
            _open.Show();
        }
        _open.WindowState = WindowState.Normal;
        _open.Activate();
    }

    internal StorageWindow()
    {
        _folder = _profile;
        Ask = (message, yes) => GlassDialog.Confirm(UiText.Get("StorageTitle"), message, yes, UiText.Get("WifiCancel"), owner: this);
        ToBin = paths => FileOperations.DeleteAsync(paths, false, new WindowInteropHelper(this).Handle, alone: true);
        Empty = () => StorageScan.EmptyBin(new WindowInteropHelper(this).Handle);

        Title = UiText.Get("StorageTitle");
        Width = 760;
        Height = 560;
        MinWidth = 760;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FlowDirection = UiText.Current.FlowDirection;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");

        _scan = Button("StorageScan", () =>
        {
            if (_busy) _cancel?.Cancel();
            else _ = ScanAsync();
        });
        var top = new DockPanel { Margin = new Thickness(12, 12, 12, 0) };
        DockPanel.SetDock(_scan, Dock.Left);
        top.Children.Add(_scan);
        _status.Text = UiText.Get("StorageStart");
        _status.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_status);

        _back = Button("StorageBack", () => { if (!_busy && _history.TryPop(out var folder)) _ = ShowFolder(folder); });
        _back.IsEnabled = false;
        _choose = Button("StorageChoose", () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = UiText.Get("StorageChoose") };
            if (dialog.ShowDialog(this) == true) LookInside(dialog.FolderName);
        });
        var folderButtons = new WrapPanel();
        folderButtons.Children.Add(_back);
        folderButtons.Children.Add(_choose);
        _folderPath.FlowDirection = FlowDirection.LeftToRight; // a path read right to left is not the path
        _folderPath.Text = _folder;
        _tabs.Items.Add(Tab("StorageFolders", Page([folderButtons, _folderPath, _folderNote], _folders)));

        _downloads = new Cleanup(this, "StorageDownloads", "StorageDownloadsHint");
        _temp = new Cleanup(this, "StorageTemp", "StorageTempHint");

        _emptyButton = Button("StorageEmpty", () => _ = EmptyAsync());
        _emptyButton.IsEnabled = false;
        _emptyButton.HorizontalAlignment = HorizontalAlignment.Left;
        _tabs.Items.Add(Tab("StorageBin", Page([Note(UiText.Get("StorageBinHint")), _binSize, _emptyButton], null)));

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(_tabs);
        Content = root;
        Closed += (_, _) => _cancel?.Cancel();
    }

    /// <summary>One tab of files that can be ticked and moved to the Recycle Bin.</summary>
    private sealed class Cleanup
    {
        private readonly StorageWindow _window;
        private readonly string _title;
        private readonly TabItem _tab;
        private readonly TextBlock _summary = Note("");
        private readonly ListBox _list = List();
        private readonly Button _all, _none, _delete;
        internal List<Row> Rows { get; private set; } = [];

        internal Cleanup(StorageWindow window, string title, string hint)
        {
            _window = window;
            _title = title;
            _all = window.Button("StorageTickAll", () => Tick(true));
            _none = window.Button("StorageTickNone", () => Tick(false));
            _delete = window.Button("StorageRecycle", () => _ = window.RecycleAsync(this));
            var buttons = new WrapPanel();
            buttons.Children.Add(_all);
            buttons.Children.Add(_none);
            buttons.Children.Add(_delete);
            _list.ItemTemplate = FileRow();
            _tab = Tab(title, Page([Note(UiText.Get(hint)), _summary, buttons], _list));
            window._tabs.Items.Add(_tab);
            Refresh();
        }

        internal void Show(OldFiles found)
        {
            Rows = found.Largest.Select(file => new Row(file, Refresh)).ToList();
            _list.ItemsSource = Rows;
            _tab.Header = UiText.Get(_title) + Environment.NewLine + Size(found.Size); // two lines: the sidebar is narrow
            var text = found.Refused ? UiText.Get("StorageTooBroad")
                : found.Count == 0 ? UiText.Get("StorageNothing")
                : found.Count > Rows.Count ? UiText.Format("StorageShowing", Rows.Count, found.Count, Size(found.Size))
                : UiText.Format("StorageFound", found.Count, Size(found.Size));
            _summary.Text = string.Join(Environment.NewLine, new[] { text }.Concat(Skipped(found.NoAccess, found.CloudOnly)));
            Refresh();
        }

        internal void Remove(IReadOnlyList<ScannedFile> gone)
        {
            var removed = gone.ToHashSet();
            Rows = Rows.Where(row => !removed.Contains(row.File)).ToList();
            _list.ItemsSource = Rows;
            _tab.Header = UiText.Get(_title); // the old total is no longer true
            _summary.Text = "";
            foreach (var row in Rows) row.Ticked = false;
            Refresh();
        }

        private void Tick(bool value)
        {
            foreach (var row in Rows) row.Ticked = value;
        }

        internal void Refresh()
        {
            _list.IsEnabled = !_window._busy;
            _all.IsEnabled = _none.IsEnabled = !_window._busy && Rows.Count > 0;
            _delete.IsEnabled = !_window._busy && Rows.Any(row => row.Ticked);
        }
    }

    internal sealed class Row(ScannedFile file, Action changed) : INotifyPropertyChanged
    {
        private bool _ticked;
        public event PropertyChangedEventHandler? PropertyChanged;
        internal ScannedFile File => file;
        public string Name => Path.GetFileName(file.Path);
        public string Folder => Path.GetRelativePath(file.Root, Path.GetDirectoryName(file.Path)!) is var folder && folder == "." ? "" : folder;
        public string SizeText => Size(file.Size);
        public string Spoken => $"{Name}, {SizeText}, {Folder}";

        public bool Ticked
        {
            get => _ticked;
            set
            {
                if (_ticked == value) return;
                _ticked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Ticked)));
                changed();
            }
        }
    }

    internal string Status => _status.Text;
    internal IReadOnlyList<Row> DownloadRows => _downloads.Rows;
    internal IReadOnlyList<Row> TempRows => _temp.Rows;

    internal void ShowDownloads(OldFiles found) => _downloads.Show(found);
    internal void ShowTemp(OldFiles found) => _temp.Show(found);

    internal void ShowFolders(string folder, FolderSizes found)
    {
        _folder = folder;
        _folderPath.Text = folder;
        var lines = new List<string> { UiText.Format("StorageTotal", Size(found.Total)), UiText.Format("StorageLoose", Size(found.Loose)) };
        lines.AddRange(Skipped(found.NoAccess, found.CloudOnly));
        lines.Add(UiText.Get("StorageSizesNote"));
        _folderNote.Text = string.Join(Environment.NewLine, lines);
        _folders.Items.Clear();
        foreach (var item in found.Largest) _folders.Items.Add(FolderRow(item));
        if (found.Largest.Count == 0) _folders.Items.Add(Note(UiText.Get("StorageNothing")));
    }

    internal void ShowBin((long Bytes, long Items)? bin)
    {
        _bin = bin;
        _binSize.Text = bin is { } b ? UiText.Format("StorageBinSize", b.Items, Size(b.Bytes)) : UiText.Get("StorageBinUnknown");
        _emptyButton.IsEnabled = !_busy && bin is { Items: > 0 };
    }

    private FrameworkElement FolderRow(FolderSize item)
    {
        var name = Path.GetFileName(item.Path);
        var text = new DockPanel { Width = 390 };
        var size = new TextBlock { Text = Size(item.Size), Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(size, Dock.Right);
        text.Children.Add(size);
        text.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, FlowDirection = FlowDirection.LeftToRight });
        var inside = new Button { Content = text, ToolTip = UiText.Get("StorageLookInside"), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 6, 10, 6) };
        AutomationProperties.SetName(inside, $"{name}, {Size(item.Size)}, {UiText.Get("StorageLookInside")}");
        inside.Click += (_, _) => LookInside(item.Path);
        var open = new Button { Content = UiText.Get("StorageOpen"), Padding = new Thickness(10, 6, 10, 6) };
        AutomationProperties.SetName(open, $"{UiText.Get("StorageOpen")}: {name}");
        open.Click += (_, _) => OpenFolder(item.Path);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(inside);
        row.Children.Add(open);
        return row;
    }

    private void LookInside(string folder)
    {
        if (_busy) return;
        _history.Push(_folder);
        _ = ShowFolder(folder);
    }

    private Task ShowFolder(string folder)
    {
        _folder = folder;
        _folderPath.Text = folder;
        _folders.Items.Clear();
        _folderNote.Text = "";
        return ScanAsync(foldersOnly: true);
    }

    // Not Ui.Open: it writes the path into the trace when Windows cannot open it.
    private static void OpenFolder(string folder)
    {
        var target = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar; // only ever a folder
        if (!ShortcutPolicy.Allowed(target) || !Directory.Exists(target)) return;
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
    }

    private async Task ScanAsync(bool foldersOnly = false)
    {
        if (_busy) return;
        using var cancel = _cancel = new CancellationTokenSource();
        var token = cancel.Token;
        var folder = _folder;
        SetBusy(true, scanning: true);
        Say(UiText.Format("StorageScanning", 0));
        Action<long> progress = files => Dispatcher.BeginInvoke(() =>
        {
            if (_cancel == cancel && _busy) _status.Text = UiText.Format("StorageScanning", files);
        });
        try
        {
            if (!foldersOnly)
            {
                var now = DateTime.UtcNow;
                ShowBin(await Task.Run(QueryBin)); // a full bin takes Windows a while to answer
                ShowDownloads(await StorageScan.Low(() => StorageScan.Old(StorageScan.Resolve(MainWindow.DownloadsFolder()), DownloadAge, false, now, token, progress: progress)));
                ShowTemp(await StorageScan.Low(() => StorageScan.Old(StorageScan.Resolve(Path.GetTempPath()), TempAge, true, now, token, progress: progress)));
            }
            var found = await StorageScan.Low(() => StorageScan.Folders(folder, token, progress));
            if (!token.IsCancellationRequested) ShowFolders(folder, found);
            Say(UiText.Get("StorageDone"));
        }
        catch (OperationCanceledException) { Say(UiText.Get("StorageStopped")); }
        // Without the message: it would name a file.
        catch (Exception ex)
        {
            AppLog.Write("Storage scan failed: " + ex.GetType().Name);
            Say(UiText.Get("StorageFailed"));
        }
        finally
        {
            _cancel = null;
            SetBusy(false);
        }
    }

    internal async Task EmptyAsync()
    {
        if (_busy) return;
        SetBusy(true); // before the first wait, or a second click would ask twice
        try
        {
            if (await Task.Run(QueryBin) is not { Items: > 0 } before) return;
            if (!Ask(UiText.Format("StorageEmptyAsk", before.Items, Size(before.Bytes)), UiText.Get("StorageEmpty"))) return;
            await Empty();
            var after = await Task.Run(QueryBin);
            ShowBin(after);
            Say(after is { } left && left.Items < before.Items
                ? UiText.Format("StorageEmptied", Size(Math.Max(0, before.Bytes - left.Bytes)))
                : UiText.Get("StorageEmptyFailed"));
        }
        finally { SetBusy(false); }
    }

    private async Task RecycleAsync(Cleanup list)
    {
        var files = list.Rows.Where(row => row.Ticked).Select(row => row.File).ToList();
        if (_busy || files.Count == 0) return;
        if (!Ask(UiText.Format("StorageRecycleAsk", files.Count, Size(files.Sum(f => f.Size))), UiText.Get("StorageRecycle"))) return;
        SetBusy(true);
        try
        {
            var before = await Task.Run(QueryBin);
            var result = await StorageScan.Recycle(files, ToBin, HasBin);
            list.Remove(result.Moved);
            var after = await Task.Run(QueryBin);
            // Windows may have deleted for good (too large for the bin, or the bin is off): the bin is named only if it grew.
            var binned = before is { } was && after is { } holds && holds.Items - was.Items >= result.Moved.Count;
            var lines = new List<string> { UiText.Format(binned ? "StorageMoved" : "StorageRemoved", result.Moved.Count, Size(result.Moved.Sum(f => f.Size))) };
            foreach (var (key, count) in new[]
            {
                ("StorageLeftInUse", result.InUse), ("StorageLeftChanged", result.Changed), ("StorageLeftNoBin", result.NoBin), ("StorageNotMoved", result.NotMoved)
            })
                if (count > 0) lines.Add(UiText.Format(key, count));
            ShowBin(after);
            Say(string.Join(Environment.NewLine, lines));
        }
        finally { SetBusy(false); }
    }

    internal Task RecycleDownloadsAsync() => RecycleAsync(_downloads);

    private void SetBusy(bool busy, bool scanning = false)
    {
        _busy = busy;
        _scan.Content = UiText.Get(scanning ? "StorageStop" : "StorageScan");
        AutomationProperties.SetName(_scan, (string)_scan.Content);
        _scan.IsEnabled = !busy || scanning;
        _choose.IsEnabled = _folders.IsEnabled = !busy;
        _back.IsEnabled = !busy && _history.Count > 0;
        _emptyButton.IsEnabled = !busy && _bin is { Items: > 0 };
        _downloads.Refresh();
        _temp.Refresh();
    }

    private void Say(string text)
    {
        _status.Text = text;
        ScreenReader.Announce(_status, text, polite: true);
    }

    private static IEnumerable<string> Skipped(int noAccess, long cloudOnly)
    {
        if (noAccess > 0) yield return UiText.Format("StorageNoAccess", noAccess);
        if (cloudOnly > 0) yield return UiText.Format("StorageCloud", cloudOnly);
    }

    // Between left-to-right marks: in Arabic "1.9 GB" would otherwise read "GB 1.9".
    private static string Size(long bytes) => "\u200E" + (bytes <= 0 ? "0 KB" : WallpaperProbe.FormatSize(bytes)) + "\u200E";

    private Button Button(string key, Action run)
    {
        var label = UiText.Get(key);
        var button = new Button { Content = label, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 8) };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };

    private static TabItem Tab(string key, FrameworkElement content) => new() { Header = UiText.Get(key), Content = content };

    private static DockPanel Page(FrameworkElement[] top, ListBox? list)
    {
        var page = new DockPanel { Margin = new Thickness(14, 14, 14, 10), LastChildFill = list is not null };
        foreach (var element in top)
        {
            DockPanel.SetDock(element, Dock.Top);
            page.Children.Add(element);
        }
        if (list is not null) page.Children.Add(list);
        return page;
    }

    // Rows are not selected, only their controls take the focus; a long list builds only what is in view.
    private static ListBox List()
    {
        var list = new ListBox { Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.SetResourceReference(ForegroundProperty, "TextPrimary");
        list.ItemContainerStyle = (Style)XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ListBoxItem">
              <Setter Property="Focusable" Value="False"/>
              <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ListBoxItem">
                <ContentPresenter Margin="0,3"/>
              </ControlTemplate></Setter.Value></Setter>
            </Style>
            """);
        return list;
    }

    private static DataTemplate FileRow() => (DataTemplate)XamlReader.Parse("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <CheckBox IsChecked="{Binding Ticked, Mode=TwoWay}" AutomationProperties.Name="{Binding Spoken}">
            <StackPanel Orientation="Horizontal">
              <StackPanel Width="400">
                <TextBlock Text="{Binding Name}" TextTrimming="CharacterEllipsis" FlowDirection="LeftToRight"/>
                <TextBlock Text="{Binding Folder}" TextTrimming="CharacterEllipsis" FlowDirection="LeftToRight" FontSize="11" Opacity="0.65"/>
              </StackPanel>
              <TextBlock Text="{Binding SizeText}" Margin="12,0,0,0" VerticalAlignment="Center"/>
            </StackPanel>
          </CheckBox>
        </DataTemplate>
        """);
}
