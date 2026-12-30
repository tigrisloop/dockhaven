using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Dockhaven.Files;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>The apps WinGet has updates for. Nothing is installed before the list was shown and answered with yes.</summary>
internal sealed class AppUpdatesWindow : Window
{
    private static AppUpdatesWindow? _open;
    private static int _batches;

    /// <summary>May the dock end? While a batch runs, the apps after the current one would be dropped, so <paramref name="ask"/> first.</summary>
    internal static bool MayQuit(Func<bool> ask) => _batches == 0 || ask();

    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<(int Code, string Output)>> _run;
    private readonly Func<string?> _blocked;
    private readonly Func<string, string, string, bool> _ask; // question, what it is about, the yes button
    private readonly StackPanel _list = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _check, _selected, _all, _stop;
    private readonly CancellationTokenSource _closed = new();
    private bool _listing, _installing, _stopAsked;

    internal static void Open()
    {
        if (_open is null)
        {
            AppUpdatesWindow? window = null;
            window = new(WinGetUpdates.Run, WinGetUpdates.Blocked, (question, about, yes) => Ask(window!, question, about, yes));
            window.Closed += (_, _) => _open = null;
            window.Loaded += async (_, _) => await window.Check();
            _open = window;
            window.Show();
        }
        _open.Activate();
    }

    internal AppUpdatesWindow(Func<IReadOnlyList<string>, CancellationToken, Task<(int Code, string Output)>> run,
        Func<string?> blocked, Func<string, string, string, bool> ask)
    {
        (_run, _blocked, _ask) = (run, blocked, ask);
        Title = UiText.Get("SetPage_AppUpdates");
        Width = 660;
        Height = 480;
        MinWidth = 420;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        SetBinding(FlowDirectionProperty, new Binding(nameof(UiText.FlowDirection)) { Source = UiText.Current });

        Button Make(string key, Action click)
        {
            var button = new Button { Content = UiText.Get(key), Padding = new(16, 6, 16, 6), Margin = new(0, 8, 8, 0) };
            AutomationProperties.SetName(button, UiText.Get(key));
            button.SetResourceReference(StyleProperty, "SettingsButton");
            button.Click += (_, _) => click();
            return button;
        }
        _check = Make("AppUpdatesCheck", () => _ = Check());
        _selected = Make("AppUpdatesSelected", () => _ = Install(all: false));
        _all = Make("AppUpdatesAll", () => _ = Install(all: true));
        _stop = Make("AppUpdatesStop", StopAfterThis);
        _selected.IsEnabled = _all.IsEnabled = false;
        _stop.Visibility = Visibility.Collapsed;

        var buttons = new WrapPanel();
        foreach (var button in new[] { _check, _selected, _all, _stop }) buttons.Children.Add(button);
        var footer = new StackPanel { Margin = new(0, 8, 0, 0) };
        footer.Children.Add(new ScrollViewer { Content = _status, MaxHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        footer.Children.Add(buttons);
        DockPanel.SetDock(footer, Dock.Bottom);
        var root = new DockPanel { Margin = new(18) };
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        _list.SizeChanged += (_, _) => { foreach (var box in Boxes) ((TextBlock)box.Content).MaxWidth = TextWidth; };

        Closing += (_, e) =>
        {
            if (!_installing) return;
            e.Cancel = true; // "Stop after this app" is the way out of a running batch
            Say(UiText.Get("AppUpdatesCloseWait"));
        };
        Closed += (_, _) => _closed.Cancel();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private static bool Ask(Window owner, string question, string about, string yes)
    {
        var (dialog, box) = GlassDialog.BuildCommand(owner.Title, question, about, yes, UiText.Get("WifiCancel"));
        box.MaxHeight = 260;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        dialog.Owner = owner;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        return dialog.ShowDialog() == true;
    }

    private static string Join(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines.Where(line => line.Length > 0));

    internal string Status => _status.Text;

    private void Say(string text)
    {
        _status.Text = text;
        if (text.Length > 0) ScreenReader.Announce(_status, text, polite: true);
    }

    private bool AskTerms(string output) =>
        _ask(UiText.Get("AppUpdatesTerms"), string.Join(Environment.NewLine, WinGetUpdates.Lines(output).Where(l => l.Length > 0)),
            UiText.Get("AppUpdatesAccept"));

    private async Task<(int Code, string Output)> List(bool acceptSource)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2)); // a first run fetches the sources
        return await _run(WinGetUpdates.ListArgs(acceptSource), timeout.Token);
    }

    private IEnumerable<CheckBox> Boxes => _list.Children.OfType<CheckBox>();

    // The mark at the end keeps a version's closing bracket in its place in a right-to-left window.
    private static string Line(WinGetUpdates.Update u, string gap) => $"{u.Name}{gap}{u.Installed} → {u.Available}\u200E";

    /// <summary>The check box style gives its text all the width it asks for, so long names are told where to wrap.</summary>
    private double TextWidth => _list.ActualWidth > 40 ? _list.ActualWidth - 40 : 560;

    private void SetButtons()
    {
        var idle = !_listing && !_installing;
        _check.IsEnabled = _list.IsEnabled = idle;
        _selected.IsEnabled = idle && Boxes.Any(box => box.IsChecked == true);
        _all.IsEnabled = idle && Boxes.Any(box => !((WinGetUpdates.Update)box.Tag).OnlyByName);
        _stop.Visibility = _installing ? Visibility.Visible : Visibility.Collapsed;
        _stop.IsEnabled = !_stopAsked;
    }

    internal async Task Check()
    {
        if (_listing || _installing) return;
        _listing = true;
        _list.Children.Clear();
        SetButtons();
        try
        {
            if (_blocked() is { } why) { Say(UiText.Get(why)); return; }
            Say(UiText.Get("AppUpdatesChecking"));
            var (code, output) = await List(acceptSource: false);
            if (code == WinGetUpdates.SourceAgreements && !_closed.IsCancellationRequested)
            {
                if (!AskTerms(output)) { Say(UiText.Get("AppUpdatesDeclined")); return; }
                (code, output) = await List(acceptSource: true);
            }
            if (_closed.IsCancellationRequested) return;
            foreach (var update in WinGetUpdates.Read(output))
            {
                var text = Line(update, "  ·  ");
                if (update.OnlyByName) text = UiText.Format("AppUpdatesByName", text);
                var box = new CheckBox
                {
                    Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = TextWidth }, Tag = update,
                    ToolTip = update.Id, Margin = new(0, 4, 0, 4)
                };
                AutomationProperties.SetName(box, text);
                box.Checked += (_, _) => SetButtons();
                box.Unchecked += (_, _) => SetButtons();
                _list.Children.Add(box);
            }
            var result = Boxes.Any() ? "" : UiText.Get(code == 0 ? "AppUpdatesNone" : "AppUpdatesListFailed");
            Say(Join(WinGetUpdates.Notes(output).Prepend(result)));
        }
        catch (OperationCanceledException)
        {
            if (!_closed.IsCancellationRequested) Say(UiText.Get("AppUpdatesTimeout"));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            AppLog.Write("WinGet list: " + ex.Message);
            Say(UiText.Get("AppUpdatesError"));
        }
        finally
        {
            _listing = false;
            SetButtons();
        }
    }

    internal void StopAfterThis()
    {
        if (!_installing) return;
        _stopAsked = true;
        SetButtons();
        Say(UiText.Get("AppUpdatesStopping"));
    }

    internal async Task Install(bool all)
    {
        if (_listing || _installing) return;
        var boxes = Boxes.Where(box => all ? !((WinGetUpdates.Update)box.Tag).OnlyByName : box.IsChecked == true).ToList();
        var batch = boxes.Select(box => (WinGetUpdates.Update)box.Tag).ToArray();
        if (batch.Length == 0) return;
        if (!_ask(UiText.Get("AppUpdatesConfirm"),
                string.Join(Environment.NewLine, batch.Select(u => Line(u, "  "))),
                UiText.Get("AppUpdatesConfirmYes"))) return;
        var results = new List<string>();
        _installing = true;
        _batches++;
        _stopAsked = false;
        SetButtons();
        try
        {
            await FileOperations.Tracked(async () => // an automatic update of the dock waits
            {
                for (var i = 0; i < batch.Length; i++)
                {
                    if (_stopAsked) { results.Add(UiText.Format("AppUpdatesSkipped", batch.Length - i)); break; }
                    Say(UiText.Format("AppUpdatesProgress", i + 1, batch.Length, batch[i].Name));
                    results.Add(await Upgrade(batch[i]));
                }
                return true;
            });
        }
        finally
        {
            _installing = false;
            _batches--;
            SetButtons();
        }
        await Check();
        Say(Join(results.Append(Status))); // the results, then what the new list has to say
    }

    private async Task<string> Upgrade(WinGetUpdates.Update update)
    {
        bool source = false, package = false;
        try
        {
            while (true)
            {
                // No token: a running installer is never ended.
                var (code, output) = await _run(WinGetUpdates.UpgradeArgs(update, source, package), CancellationToken.None);
                if (code == 0) return UiText.Format("AppUpdatesDone", update.Name);
                if (code == WinGetUpdates.SourceAgreements && !source || code == WinGetUpdates.PackageAgreements && !package)
                {
                    if (!AskTerms(output)) return UiText.Format("AppUpdatesNotAccepted", update.Name);
                    if (code == WinGetUpdates.SourceAgreements) source = true;
                    else package = true;
                    continue;
                }
                return UiText.Format("AppUpdatesFailed", update.Name, $"0x{code:X8}",
                    WinGetUpdates.Lines(output).LastOrDefault(l => l.Length > 0) ?? "");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return UiText.Format("AppUpdatesFailed", update.Name, "", ex.Message);
        }
    }
}
