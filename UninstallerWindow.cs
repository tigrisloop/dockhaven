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
/// Uninstall programs: the installed programs, each removed by its own uninstaller, and afterwards what it may have left
/// behind. Nothing is ticked beforehand. No window: nothing runs.
/// </summary>
internal sealed class UninstallerWindow : Window
{
    private const string AppsPage = "ms-settings:appsfeatures";
    private static UninstallerWindow? _open;

    // Windows: replaced in tests.
    internal Func<string, string, bool> AskCommand;
    internal Func<string, string, bool> Ask;
    internal Func<ProcessStartInfo, Task<int?>> Start = StartProcess;
    internal Func<IReadOnlyList<(int Id, int Parent)>> Running = ProcessTree.Running;
    internal Func<CancellationToken, Task> Pause = cancel => Task.Delay(500, cancel);
    internal Func<string, bool> Exists = File.Exists;
    internal Action<string> OpenTarget = OpenNow;
    internal Func<(long Bytes, long Items)?> QueryBin = () => StorageScan.QueryBin();
    internal Func<RemovalSteps> Steps;

    private readonly IRegistry _registry;
    private readonly LeftoverRoots _roots;
    private readonly TextBox _search = new() { Padding = new Thickness(8, 5, 8, 5), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = Note(""), _leftoverNote = Note("");
    private readonly ListBox _programList = new(), _leftoverList = new();
    private readonly TextBox _report = new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 150, Visibility = Visibility.Collapsed,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0)
    };
    private readonly Button _refresh, _uninstall, _scan, _stop, _remove;
    private readonly TabControl _tabs = new() { TabStripPlacement = Dock.Left };
    private List<InstalledProgram> _programs = [];
    private InstalledProgram? _removed;
    private CancellationTokenSource? _cancel;
    private bool _busy, _removing;

    internal static void Open(string? search = null)
    {
        if (_open is null)
        {
            _open = new UninstallerWindow(new WindowsRegistry(), LeftoverRoots.ThisPc());
            _open.Closed += (_, _) => _open = null;
            _open.Show();
            _ = _open.Begin(search);
        }
        else if (search is not null && !_open._busy) _open.Search = search;
        _open.WindowState = WindowState.Normal;
        _open.Activate();
    }

    /// <summary>"Uninstall…" on an app of the app grid.</summary>
    internal static void OpenFor(InstalledApp app, Action<string>? openTarget = null, Action<string>? open = null)
    {
        // A Store app (its id is "family!app") has no entry in these lists: Windows' page is where it is removed.
        if (app.Id.Contains('!')) (openTarget ?? OpenNow)(AppsPage);
        else (open ?? Open)(app.Name);
    }

    /// <summary>The first read. The search goes in before it: while reading, the window is busy.</summary>
    internal Task Begin(string? search)
    {
        if (search is not null) Search = search;
        return Load();
    }

    internal UninstallerWindow(IRegistry registry, LeftoverRoots roots)
    {
        _registry = registry;
        _roots = roots;
        AskCommand = (message, command) => GlassDialog.ConfirmCommand(UiText.Get("UninstallTitle"), message, command,
            UiText.Get("UninstallRun"), UiText.Get("WifiCancel"), this);
        Ask = (message, yes) => GlassDialog.Confirm(UiText.Get("UninstallTitle"), message, yes, UiText.Get("WifiCancel"), owner: this);
        Steps = () => LeftoverRemoval.ThisPc(_registry, _roots,
            path => Ask(UiText.Format("UninstallForGood", path), UiText.Get("UninstallDeleteForGood")),
            path => FileOperations.DeleteAsync([path], false, new WindowInteropHelper(this).Handle, alone: true), this);

        Title = UiText.Get("UninstallTitle");
        Width = 780;
        Height = 580;
        MinWidth = 780; // the leftover rows have a fixed width
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FlowDirection = UiText.Current.FlowDirection;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");

        _refresh = Button("UninstallRefresh", () => _ = Load());
        _stop = Button("UninstallStop", () => _cancel?.Cancel());
        _stop.Visibility = Visibility.Collapsed;
        _uninstall = Button("UninstallRun", () => _ = UninstallAsync());
        _scan = Button("UninstallScan", () => _ = ScanAsync());
        _remove = Button("UninstallRemove", () => _ = RemoveAsync());

        AutomationProperties.SetName(_search, UiText.Get("UninstallSearch"));
        _search.ToolTip = UiText.Get("UninstallSearch");
        _search.TextChanged += (_, _) => Filter();
        var searchRow = new DockPanel();
        DockPanel.SetDock(_refresh, Dock.Right);
        _refresh.Margin = new Thickness(8, 0, 0, 0);
        searchRow.Children.Add(_refresh);
        var searchLabel = new TextBlock { Text = UiText.Get("UninstallSearch"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(searchLabel, Dock.Left);
        searchRow.Children.Add(searchLabel);
        searchRow.Children.Add(_search);

        var statusRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(_stop, Dock.Right);
        statusRow.Children.Add(_stop);
        _status.Text = UiText.Get("UninstallStart");
        statusRow.Children.Add(_status);

        var top = new StackPanel { Margin = new Thickness(12, 12, 12, 0) };
        top.Children.Add(searchRow);
        top.Children.Add(statusRow);

        _programList.ItemTemplate = (DataTemplate)XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <StackPanel Margin="4,3">
                <TextBlock Text="{Binding Name}" TextTrimming="CharacterEllipsis"/>
                <TextBlock Text="{Binding Detail}" FontSize="11" Opacity="0.65" TextTrimming="CharacterEllipsis"/>
              </StackPanel>
            </DataTemplate>
            """);
        _programList.SelectionChanged += (_, _) => Refresh();
        _leftoverList.ItemTemplate = (DataTemplate)XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <CheckBox IsChecked="{Binding Ticked, Mode=TwoWay}" AutomationProperties.Name="{Binding Spoken}" Margin="4,3">
                <StackPanel Width="510">
                  <TextBlock Text="{Binding Path}" TextWrapping="Wrap" FlowDirection="LeftToRight"/>
                  <TextBlock Text="{Binding Detail}" FontSize="11" Opacity="0.65" TextWrapping="Wrap"/>
                </StackPanel>
              </CheckBox>
            </DataTemplate>
            """);
        foreach (var list in new[] { _programList, _leftoverList })
        {
            list.Background = System.Windows.Media.Brushes.Transparent;
            list.BorderThickness = new Thickness(0);
            list.SetResourceReference(ForegroundProperty, "TextPrimary");
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        }
        AutomationProperties.SetName(_programList, UiText.Get("UninstallPrograms"));
        AutomationProperties.SetName(_leftoverList, UiText.Get("UninstallLeftovers"));
        AutomationProperties.SetName(_report, UiText.Get("UninstallReport"));

        _tabs.Items.Add(new TabItem
        {
            Header = UiText.Get("UninstallPrograms"),
            Content = Page(null, [Buttons(_uninstall, _scan, Button("UninstallWindowsPage", () => OpenTarget(AppsPage)))], _programList)
        });
        _leftoverNote.Text = UiText.Get("UninstallLeftoversStart");
        _tabs.Items.Add(new TabItem
        {
            Header = UiText.Get("UninstallLeftovers"),
            Content = Page(_leftoverNote,
                [_report, Buttons(_remove, Button("UninstallBackups", () => OpenTarget(LeftoverRemoval.BackupFolder + Path.DirectorySeparatorChar)))], _leftoverList)
        });

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(_tabs);
        Content = root;
        // A removal is not left half done by closing the window.
        Closing += (_, e) => e.Cancel = _removing;
        Closed += (_, _) => _cancel?.Cancel();
        Refresh();
    }

    internal sealed class ProgramRow(InstalledProgram program)
    {
        internal InstalledProgram Program => program;
        public string Name => program.Name;
        public string Detail => string.Join("  ·  ", new[]
        {
            program.Publisher, program.Version.Length > 0 ? "\u200E" + program.Version + "\u200E" : "", program.Size > 0 ? Size(program.Size) : ""
        }.Where(part => part.Length > 0));
        public override string ToString() => $"{Name}, {Detail}";
    }

    internal sealed class LeftoverRow(Leftover item, Action changed) : INotifyPropertyChanged
    {
        private bool _ticked;
        public event PropertyChangedEventHandler? PropertyChanged;
        internal Leftover Item => item;
        public string Path => item.Path;

        public string Detail
        {
            get
            {
                var kind = UiText.Get(item.Key is null ? "UninstallFolder" : "UninstallKey");
                var confidence = UiText.Get(item.Confidence switch { Confidence.High => "UninstallHigh", Confidence.Medium => "UninstallMedium", _ => "UninstallLow" });
                var why = UiText.Get(item.Reason switch
                {
                    LeftoverReason.InstallFolder => "UninstallWhyInstall",
                    LeftoverReason.ProgramFile => "UninstallWhyFile",
                    LeftoverReason.KeyHoldsFolder => "UninstallWhyPath",
                    _ => "UninstallWhyName"
                });
                return string.Join("  ·  ", new[] { kind, UiText.Format("UninstallConfidence", confidence), why, item.Key is null ? Size(item.Size) : "" }
                    .Where(part => part.Length > 0));
            }
        }

        public string Spoken => $"{Path}, {Detail}";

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

    internal string Search { get => _search.Text; set => _search.Text = value; }
    internal string Status => _status.Text;
    internal string Report => _report.Text;
    internal IReadOnlyList<ProgramRow> ProgramRows => _programList.ItemsSource as IReadOnlyList<ProgramRow> ?? [];
    internal IReadOnlyList<LeftoverRow> LeftoverRows => _leftoverList.ItemsSource as IReadOnlyList<LeftoverRow> ?? [];
    internal void Select(string name) => _programList.SelectedItem = ProgramRows.First(row => row.Name == name);

    internal async Task Load()
    {
        if (_busy) return;
        SetBusy(true);
        Say(UiText.Get("UninstallLoading"));
        try
        {
            _programs = await Task.Run(() => InstalledPrograms.Shown(InstalledPrograms.Read(_registry)));
            Filter();
            if (ProgramRows.Count > 0) Say(UiText.Get("UninstallStart"));
        }
        finally { SetBusy(false); }
    }

    private void Filter()
    {
        var text = _search.Text.Trim();
        var rows = _programs.Where(p => text.Length == 0 || p.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || p.Publisher.Contains(text, StringComparison.CurrentCultureIgnoreCase)).Select(p => new ProgramRow(p)).ToList();
        _programList.ItemsSource = rows;
        if (rows.Count == 0 && _programs.Count > 0) Say(UiText.Get("UninstallNoMatch"));
        else if (_status.Text == UiText.Get("UninstallNoMatch")) Say(UiText.Get("UninstallStart"));
        Refresh();
    }

    internal async Task UninstallAsync()
    {
        if (_busy || _programList.SelectedItem is not ProgramRow { Program: var program }) return;
        if (InstalledPrograms.Uninstaller(program, Exists) is not { } info)
        {
            Say(UiText.Format("UninstallNoCommand", program.Name));
            OpenTarget(AppsPage);
            return;
        }
        SetBusy(true); // before the question, or a second click would ask twice
        try
        {
            var command = $"\"{info.FileName}\" {info.Arguments}".TrimEnd();
            if (!AskCommand(UiText.Format("UninstallAsk", program.Name), command)) return;
            int? id;
            try { id = await Start(info); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // no to Windows' own question
            {
                Say(UiText.Get("UninstallCancelled"));
                return;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
            {
                AppLog.Write("Uninstaller did not start: " + ex.GetType().Name);
                Say(UiText.Get("UninstallStartFailed"));
                return;
            }

            _removed = program;
            Clear();
            if (id is { } started)
            {
                using var cancel = _cancel = new CancellationTokenSource();
                _stop.Visibility = Visibility.Visible;
                Say(UiText.Format("UninstallWaiting", program.Name));
                try { await ProcessTree.Wait(started, Running, Pause, cancel.Token); }
                catch (OperationCanceledException) { }
                finally
                {
                    _cancel = null;
                    _stop.Visibility = Visibility.Collapsed;
                }
            }
            var listed = await Listed(program);
            _programs = await Task.Run(() => InstalledPrograms.Shown(InstalledPrograms.Read(_registry)));
            Filter();
            Say(UiText.Format(listed ? "UninstallStillThere" : "UninstallGone", program.Name));
        }
        finally { SetBusy(false); }
    }

    private Task<bool> Listed(InstalledProgram program) =>
        Task.Run(() => InstalledPrograms.Read(_registry).Any(p => p.Key == program.Key));

    internal async Task ScanAsync()
    {
        if (_busy || _removed is not { } removed) return;
        SetBusy(true);
        using var cancel = _cancel = new CancellationTokenSource();
        var token = cancel.Token;
        try
        {
            if (await Listed(removed))
            {
                Say(UiText.Format("UninstallStillThere", removed.Name));
                return;
            }
            Clear();
            _stop.Visibility = Visibility.Visible;
            Say(UiText.Get("UninstallScanning"));
            var found = await StorageScan.Low(() => LeftoverScan.Find(removed, InstalledPrograms.Read(_registry), _roots, _registry, token));
            _leftoverList.ItemsSource = found.Items.Select(item => new LeftoverRow(item, Refresh)).ToList();
            var lines = new List<string>
            {
                found.Items.Count == 0 ? UiText.Get("UninstallNone") : UiText.Format("UninstallFound", found.Items.Count)
            };
            if (found.Items.Count > 0) lines.Add(UiText.Get("UninstallSharedNote"));
            if (found.LeftOut > 0) lines.Add(UiText.Format("UninstallLeftOut", found.LeftOut));
            _leftoverNote.Text = string.Join(Environment.NewLine, lines);
            _tabs.SelectedIndex = 1;
            Say(lines[0]);
        }
        catch (OperationCanceledException) { Say(UiText.Get("UninstallStopped")); }
        // Without the message: it would name a folder.
        catch (Exception ex)
        {
            AppLog.Write("Leftover search failed: " + ex.GetType().Name);
            Say(UiText.Get("UninstallScanFailed"));
        }
        finally
        {
            _cancel = null;
            _stop.Visibility = Visibility.Collapsed;
            SetBusy(false);
        }
    }

    internal async Task RemoveAsync()
    {
        var ticked = LeftoverRows.Where(row => row.Ticked).Select(row => row.Item).ToList();
        if (_busy || _removed is not { } removed || ticked.Count == 0) return;
        SetBusy(true);
        try
        {
            if (!Ask(UiText.Format("UninstallRemoveAsk", ticked.Count(i => i.Key is null), ticked.Count(i => i.Key is not null)),
                    UiText.Get("UninstallRemove"))) return;
            _removing = true;
            Say(UiText.Get("UninstallRemoving"));
            var steps = Steps();
            var before = await Task.Run(QueryBin);
            var result = await LeftoverRemoval.Run(removed, ticked, steps);
            var after = await Task.Run(QueryBin);
            Show(result, steps.BackupFolder, before, after);
        }
        catch (Exception ex)
        {
            AppLog.Write("Removing leftovers failed: " + ex.GetType().Name);
            Say(UiText.Get("UninstallRemoveFailed"));
        }
        finally
        {
            _removing = false;
            SetBusy(false);
        }
    }

    private void Show(RemovalResult result, string backups, (long Bytes, long Items)? before, (long Bytes, long Items)? after)
    {
        var lines = new List<string>();
        var summary = result.Stop switch
        {
            RemovalStop.StillInstalled => UiText.Get("UninstallStopInstalled"),
            RemovalStop.ExportFailed => UiText.Format("UninstallExportFailed", result.At),
            RemovalStop.NoBin => UiText.Format("UninstallNoBin", result.At),
            RemovalStop.BinFailed => UiText.Format("UninstallBinFailed", result.At),
            _ => UiText.Format("UninstallResult", result.Gone.Count, result.Left.Count)
        };
        lines.Add(summary);
        // Windows may have deleted for good: the bin is named only when it grew.
        var folders = result.Gone.Count(i => i.Key is null);
        if (folders > 0 && before is { } was && after is { } holds && holds.Items - was.Items >= folders) lines.Add(UiText.Get("UninstallInBin"));
        lines.AddRange(result.Gone.Select(item => UiText.Format("UninstallGoneItem", item.Path)));
        lines.AddRange(result.Left.Select(left => UiText.Format(left.Why switch
        {
            KeptBecause.NotAllowed => "UninstallKeptNotAllowed",
            KeptBecause.Declined => "UninstallKeptDeclined",
            KeptBecause.NotTried => "UninstallKeptNotTried",
            _ => "UninstallKeptFailed"
        }, left.Item.Path)));
        if (result.SavedKeys) lines.Add(UiText.Format("UninstallBackupNote", backups));

        var gone = result.Gone.ToHashSet();
        _leftoverList.ItemsSource = LeftoverRows.Where(row => !gone.Contains(row.Item)).ToList();
        foreach (var row in LeftoverRows) row.Ticked = false;
        _leftoverNote.Text = LeftoverRows.Count == 0 ? "" : UiText.Format("UninstallFound", LeftoverRows.Count);
        _report.Text = string.Join(Environment.NewLine, lines);
        _report.Visibility = Visibility.Visible;
        Say(summary);
    }

    private void Clear()
    {
        _leftoverList.ItemsSource = null;
        _leftoverNote.Text = UiText.Get("UninstallLeftoversStart");
        _report.Text = "";
        _report.Visibility = Visibility.Collapsed;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Refresh();
    }

    private void Refresh()
    {
        _search.IsEnabled = _refresh.IsEnabled = _programList.IsEnabled = _leftoverList.IsEnabled = !_busy;
        _uninstall.IsEnabled = !_busy && _programList.SelectedItem is not null;
        _scan.IsEnabled = !_busy && _removed is not null;
        _remove.IsEnabled = !_busy && LeftoverRows.Any(row => row.Ticked);
    }

    private void Say(string text)
    {
        _status.Text = text;
        ScreenReader.Announce(_status, text, polite: true);
    }

    private static Task<int?> StartProcess(ProcessStartInfo info) => Task.Run(() =>
    {
        // Process.Start returns only when Windows' own question is answered, so it must not hold the window.
        using var process = Process.Start(info);
        return process?.Id;
    });

    // Not Ui.Open: it does not ask ShortcutPolicy.
    private static void OpenNow(string target)
    {
        if (!ShortcutPolicy.Allowed(target)) return;
        try
        {
            if (target.EndsWith(Path.DirectorySeparatorChar)) Directory.CreateDirectory(target); // empty until the first backup
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException) { }
    }

    // Between left-to-right marks: in Arabic "1.9 GB" would otherwise read "GB 1.9".
    private static string Size(long bytes) => "\u200E" + (bytes <= 0 ? "0 KB" : WallpaperProbe.FormatSize(bytes)) + "\u200E";

    private Button Button(string key, Action run)
    {
        var label = UiText.Get(key);
        var button = new Button { Content = label, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    private static WrapPanel Buttons(params Button[] buttons)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var button in buttons) panel.Children.Add(button);
        return panel;
    }

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private static DockPanel Page(FrameworkElement? top, FrameworkElement[] bottom, ListBox list)
    {
        var page = new DockPanel { Margin = new Thickness(12) };
        if (top is not null)
        {
            top.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(top, Dock.Top);
            page.Children.Add(top);
        }
        // Docked from the bottom edge up, so the last one comes first.
        foreach (var element in bottom.Reverse())
        {
            DockPanel.SetDock(element, Dock.Bottom);
            page.Children.Add(element);
        }
        page.Children.Add(list);
        return page;
    }
}
