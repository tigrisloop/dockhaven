using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// Startup apps: what starts when the person signs in (Run keys, Startup folders, scheduled tasks), each switched off and on
/// again the way Task Manager does. Nothing is deleted and no listed program is started. No window: nothing runs.
/// </summary>
internal sealed class StartupAppsWindow : Window
{
    private const string WindowsPage = "ms-settings:startupapps";
    private static StartupAppsWindow? _open;

    // Windows: replaced in tests.
    internal Action<string> OpenTarget = OpenNow;
    internal Func<string, IReadOnlyList<string>, Func<bool>, Task<ElevatedResult>> Elevate;

    /// <summary>Switches the selected entry off, or on again.</summary>
    internal readonly Button Toggle, StorePage;

    private readonly StartupItems _items;
    private readonly Func<string, string> _publisher;
    private readonly Button _refresh;
    private readonly ListBox _list = new();
    private readonly TextBlock _status = Note("");
    private bool _busy;

    internal static void Open()
    {
        if (_open is null)
        {
            _open = new StartupAppsWindow(StartupItems.ThisPc(), StartupItems.PublisherOf);
            _open.Closed += (_, _) => _open = null;
            _open.Show();
            _ = _open.Load();
        }
        _open.WindowState = WindowState.Normal;
        _open.Activate();
    }

    internal StartupAppsWindow(StartupItems items, Func<string, string> publisher)
    {
        _items = items;
        _publisher = publisher;
        Elevate = (tool, arguments, stillWanted) => ElevatedTool.RunAsync(tool, arguments, this, stillWanted);

        Title = UiText.Get("StartupAppsTitle");
        Width = 720;
        Height = 560;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FlowDirection = UiText.Current.FlowDirection;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");

        Toggle = Button("StartupAppsTurnOff", () => _ = ToggleAsync());
        StorePage = Button("StartupAppsWindowsPage", () => OpenTarget(WindowsPage));
        _refresh = Button("StartupAppsRefresh", () => _ = Load());

        _list.ItemTemplate = (DataTemplate)XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <StackPanel Margin="4,4">
                <TextBlock Text="{Binding Name}" TextTrimming="CharacterEllipsis"/>
                <TextBlock Text="{Binding Detail}" FontSize="11" Opacity="0.65" TextWrapping="Wrap"/>
                <TextBlock Text="{Binding Command}" FontSize="11" Opacity="0.65" TextTrimming="CharacterEllipsis"
                           ToolTip="{Binding Command}" FlowDirection="LeftToRight" HorizontalAlignment="Left"/>
              </StackPanel>
            </DataTemplate>
            """);
        _list.Background = System.Windows.Media.Brushes.Transparent;
        _list.BorderThickness = new Thickness(0);
        _list.SetResourceReference(ForegroundProperty, "TextPrimary");
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(_list, Title);
        _list.SelectionChanged += (_, _) =>
        {
            Refresh();
            if (_list.SelectedItem is Row { Item.State: StartupState.Unknown }) Say(UiText.Get("StartupAppsUnknownNote"));
        };

        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var button in new[] { Toggle, _refresh, StorePage }) buttons.Children.Add(button);
        var notes = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        notes.Children.Add(Note(UiText.Get("StartupAppsNote")));
        _status.Margin = new Thickness(0, 6, 0, 0);
        notes.Children.Add(_status);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(notes, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(notes);
        root.Children.Add(buttons);
        root.Children.Add(_list);
        Content = root;
        Refresh();
    }

    internal sealed class Row(StartupItem item, string publisher)
    {
        internal StartupItem Item => item;
        public string Name => item.Source switch
        {
            StartupSource.Task => item.Name.TrimStart('\\'),
            StartupSource.UserFolder or StartupSource.CommonFolder when item.Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) => item.Name[..^4],
            _ => item.Name
        };
        public string Command => item.Command;

        public string Detail => string.Join("  ·  ", new[]
        {
            item.State == StartupState.Unknown ? UiText.Format("StartupAppsUnknown", "\u200E" + item.Raw + "\u200E")
                : UiText.Get(item.State == StartupState.On ? "StartupAppsOn" : "StartupAppsOff"),
            publisher.Length > 0 ? "\u2068" + publisher + "\u2069" : UiText.Get("StartupAppsNoPublisher"),
            UiText.Get(item.Source switch
            {
                StartupSource.UserRun => "StartupAppsRunUser",
                StartupSource.PcRun => "StartupAppsRunPc",
                StartupSource.PcRun32 => "StartupAppsRunPc32",
                StartupSource.UserFolder => "StartupAppsFolderUser",
                StartupSource.CommonFolder => "StartupAppsFolderPc",
                _ => "StartupAppsTask"
            }),
            // Windows has no documented way to read the impact Task Manager shows.
            UiText.Get("StartupAppsImpact"),
            item.ForWholePc ? UiText.Get("StartupAppsAdmin") : ""
        }.Where(part => part.Length > 0));

        public override string ToString() => $"{Name}, {Detail}";
    }

    internal IReadOnlyList<Row> Rows => _list.ItemsSource as IReadOnlyList<Row> ?? [];
    internal string Status => _status.Text;
    internal void Select(string name) => _list.SelectedItem = Rows.First(row => row.Name == name);

    internal async Task Load()
    {
        if (_busy) return;
        SetBusy(true);
        Say(UiText.Get("StartupAppsLoading"));
        try { await Fill(); Say(Summary()); }
        finally { SetBusy(false); }
    }

    internal async Task ToggleAsync()
    {
        if (_busy || _list.SelectedItem is not Row { Item: var item } row || item.State == StartupState.Unknown) return;
        SetBusy(true); // before the question, or a second click would ask twice
        try
        {
            var on = item.State == StartupState.Off;
            var result = await _items.SetAsync(item, on, Elevate);
            await Fill();
            Say(result switch
            {
                ElevatedResult.Done => UiText.Format(on ? "StartupAppsTurnedOn" : "StartupAppsTurnedOff", row.Name),
                ElevatedResult.Declined => UiText.Get("StartupAppsDeclined"),
                _ => UiText.Format("StartupAppsFailed", row.Name)
            });
        }
        finally { SetBusy(false); }
    }

    /// <summary>Reads the list again and keeps the selection.</summary>
    private async Task Fill()
    {
        var selected = (_list.SelectedItem as Row)?.Item;
        // Off the UI thread: the tasks take a moment and so does each program's version information.
        var read = await Task.Run(() =>
        {
            var publishers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return _items.Read().Select(item =>
            {
                if (!publishers.TryGetValue(item.File, out var publisher)) publishers[item.File] = publisher = _publisher(item.File);
                return (item, publisher);
            }).ToList();
        });
        var rows = read.Select(r => new Row(r.item, r.publisher)).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _list.ItemsSource = rows;
        _list.SelectedItem = rows.FirstOrDefault(r => r.Item.Source == selected?.Source && r.Item.Name == selected.Name);
    }

    private string Summary() => _items.TasksFailed ? UiText.Get("StartupAppsTasksUnread")
        : Rows.Count == 0 ? UiText.Get("StartupAppsNone") : UiText.Format("StartupAppsCount", Rows.Count);

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Refresh();
    }

    private void Refresh()
    {
        _refresh.IsEnabled = _list.IsEnabled = !_busy;
        var item = (_list.SelectedItem as Row)?.Item;
        Toggle.IsEnabled = !_busy && item is { State: not StartupState.Unknown };
        var label = UiText.Get(item?.State == StartupState.Off ? "StartupAppsTurnOn" : "StartupAppsTurnOff");
        Toggle.Content = label;
        AutomationProperties.SetName(Toggle, label);
    }

    private void Say(string text)
    {
        _status.Text = text;
        ScreenReader.Announce(_status, text, polite: true);
    }

    // Not Ui.Open: it does not ask ShortcutPolicy.
    private static void OpenNow(string target)
    {
        if (!ShortcutPolicy.Allowed(target)) return;
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException) { }
    }

    private static Button Button(string key, Action run)
    {
        var label = UiText.Get(key);
        var button = new Button { Content = label, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
