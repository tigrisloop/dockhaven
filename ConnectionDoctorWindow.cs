using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Checks the connection step by step after Start. Each fix asks first. Nothing runs once the window is closed.</summary>
internal sealed class ConnectionDoctorWindow : Window
{
    private static ConnectionDoctorWindow? _open;

    private readonly IConnectionProbe _probe;
    private readonly Func<string, bool> _askFlush; // the command it would run
    private readonly Func<Task<bool>> _flush;
    private readonly Func<string, Window, Action, Task<ElevatedResult>> _restart; // asks itself, and says when the answer was yes
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;
    private readonly CancellationTokenSource _closed = new();
    private readonly StackPanel _lines = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
    private readonly TextBlock _warning;
    private readonly Button _start, _stopButton, _flushButton, _restartButton;
    private DoctorReport? _report;
    private CancellationTokenSource? _work; // the step that is running, for Stop and for closing
    private bool _restarting;

    private static string IpConfig => Path.Combine(Environment.SystemDirectory, "ipconfig.exe");

    internal static void Open()
    {
        if (_open is null)
        {
            ConnectionDoctorWindow? window = null;
            window = new(new SystemConnectionProbe(),
                command => GlassDialog.ConfirmCommand(window!.Title, UiText.Get("DoctorFlushAsk"), command,
                    UiText.Get("DoctorFlush"), UiText.Get("WifiCancel"), window),
                FlushDns,
                (id, owner, agreed) => ElevatedTool.RunAsync("pnputil.exe", ["/restart-device", id], command =>
                {
                    var yes = ElevatedTool.Ask(command, owner);
                    if (yes) agreed();
                    return yes;
                }, ElevatedTool.Start),
                Task.Delay);
            window.Closed += (_, _) => _open = null;
            _open = window;
            window.Show();
        }
        _open.Activate();
    }

    // Emptying the DNS cache needs no administrator rights.
    private static async Task<bool> FlushDns()
    {
        if (!ShortcutPolicy.Allowed(IpConfig)) return false;
        try
        {
            var info = new ProcessStartInfo(IpConfig) { UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("/flushdns");
            using var process = Process.Start(info);
            if (process is null) return false;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync(limit.Token);
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            AppLog.Write("Connection check, flush DNS: " + ex.Message);
            return false;
        }
    }

    internal ConnectionDoctorWindow(IConnectionProbe probe, Func<string, bool> askFlush, Func<Task<bool>> flush,
        Func<string, Window, Action, Task<ElevatedResult>> restart, Func<TimeSpan, CancellationToken, Task> wait)
    {
        (_probe, _askFlush, _flush, _restart, _wait) = (probe, askFlush, flush, restart, wait);
        Title = UiText.Get("DoctorTitle");
        Width = 520;
        Height = 520;
        MinWidth = 380;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        SetBinding(FlowDirectionProperty, new Binding(nameof(UiText.FlowDirection)) { Source = UiText.Current });

        Button Make(string text, Func<Task> click)
        {
            var button = new Button { Content = text, Padding = new(16, 6, 16, 6), Margin = new(0, 8, 8, 0) };
            AutomationProperties.SetName(button, text);
            button.SetResourceReference(StyleProperty, "SettingsButton");
            button.Click += (_, _) => _ = click();
            return button;
        }
        _start = Make(UiText.Get("DoctorStart"), Check);
        _stopButton = Make(UiText.Get("DoctorStop"), () => { Stop(); return Task.CompletedTask; });
        _flushButton = Make(UiText.Get("DoctorFlush"), Flush);
        _restartButton = Make(UiText.Get("DoctorRestart"), Restart);
        _warning = new TextBlock { Text = UiText.Get("DoctorRestartWarn"), TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };

        var intro = new TextBlock { Text = UiText.Get("DoctorIntro"), TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 12) };
        var buttons = new WrapPanel();
        foreach (var button in new[] { _start, _stopButton, _flushButton, _restartButton }) buttons.Children.Add(button);
        var footer = new StackPanel();
        footer.Children.Add(_status);
        footer.Children.Add(_warning);
        footer.Children.Add(buttons);
        DockPanel.SetDock(intro, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        var root = new DockPanel { Margin = new(18) };
        root.Children.Add(intro);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = _lines, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        Closed += (_, _) => _closed.Cancel();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        SetButtons();
    }

    internal IReadOnlyList<string> Lines => [.. _lines.Children.OfType<FrameworkElement>().Select(AutomationProperties.GetName)];
    internal string Status => _status.Text;
    internal bool OffersFlush => _flushButton.Visibility == Visibility.Visible;
    internal bool OffersRestart => _restartButton.Visibility == Visibility.Visible;

    internal bool OffersStop => _stopButton.Visibility == Visibility.Visible;

    /// <summary>Ends the check or the waiting. A restart Windows already started cannot be ended and finishes by itself.</summary>
    internal void Stop()
    {
        if (_work is not { IsCancellationRequested: false } work) return;
        work.Cancel();
        Say(UiText.Get(_restarting ? "DoctorRestartStopped" : "DoctorStopped"));
    }

    private void Say(string text)
    {
        _status.Text = text;
        if (text.Length > 0) ScreenReader.Announce(_status, text, polite: true);
    }

    private void SetButtons()
    {
        _start.IsEnabled = _flushButton.IsEnabled = _restartButton.IsEnabled = _work is null;
        _stopButton.Visibility = _work is null ? Visibility.Collapsed : Visibility.Visible;
        _flushButton.Visibility = _report?.CanFlush == true ? Visibility.Visible : Visibility.Collapsed;
        _restartButton.Visibility = _warning.Visibility = _report?.RestartId is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // One thing at a time. Stop and closing the window end it through the token.
    private async Task Busy(Func<CancellationToken, Task> step)
    {
        if (_work is not null) return;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        _work = work;
        SetButtons();
        try { await step(work.Token); }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { }
        finally
        {
            _work = null;
            _restarting = false;
            SetButtons();
        }
    }

    internal Task Check() => Busy(async cancel =>
    {
        Say(UiText.Get("DoctorChecking"));
        await Run(cancel);
        Say(UiText.Get("DoctorDone"));
    });

    private async Task Run(CancellationToken cancel)
    {
        _report = null;
        _lines.Children.Clear();
        SetButtons();
        var report = await ConnectionDoctor.CheckAsync(_probe, cancel);
        cancel.ThrowIfCancellationRequested();
        _report = report;
        foreach (var line in _report.Lines) Add(line);
    }

    private void Add(DoctorLine line)
    {
        var (mark, state) = line.State switch
        {
            DoctorState.Ok => ("✓", "DoctorStateOk"),
            DoctorState.Note => ("!", "DoctorStateNote"),
            DoctorState.Failed => ("✕", "DoctorStateFailed"),
            _ => ("–", "DoctorStateSkipped")
        };
        var text = UiText.Format(line.Key, line.Arg);
        var symbol = new TextBlock { Text = mark, Width = 24, FontWeight = FontWeights.Bold, FontSize = 14 };
        if (line.State != DoctorState.Skipped)
            symbol.Foreground = Widgets.Ui.Solid(line.State switch { DoctorState.Ok => "#FF30A14E", DoctorState.Note => "#FFC98A00", _ => "#FFE5484D" });
        DockPanel.SetDock(symbol, Dock.Left);
        var row = new DockPanel { Margin = new(0, 4, 0, 4) };
        row.Children.Add(symbol);
        row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        // The mark alone says nothing to a screen reader.
        AutomationProperties.SetName(row, $"{UiText.Get(state)}: {text}");
        _lines.Children.Add(row);
    }

    internal Task Flush() => Busy(async cancel =>
    {
        if (_report?.CanFlush != true || !_askFlush(IpConfig + " /flushdns")) return;
        cancel.ThrowIfCancellationRequested();
        var done = await _flush();
        cancel.ThrowIfCancellationRequested();
        if (done) await Run(cancel);
        Say(UiText.Get(done ? "DoctorFlushDone" : "DoctorFlushFailed"));
    });

    internal Task Restart() => Busy(async cancel =>
    {
        if (_report is not { RestartId: { } id, Adapter: { } adapter }) return;
        // Said once the person has agreed, not while the question is open.
        void Agreed()
        {
            _restarting = true;
            Say(UiText.Get("DoctorRestarting"));
        }
        var outcome = await ConnectionDoctor.RestartAsync(_probe, adapter.Id, id, device => _restart(device, this, Agreed), _wait, cancel);
        if (outcome == RestartOutcome.Declined) { Say(UiText.Get("DoctorRestartDeclined")); return; }
        await Run(cancel);
        Say(outcome switch
        {
            RestartOutcome.Back => UiText.Get("DoctorRestartBack"),
            RestartOutcome.NotBack => UiText.Format("DoctorRestartLost", adapter.Name),
            RestartOutcome.NoAddress => UiText.Format("DoctorRestartNoAddress", adapter.Name),
            _ => UiText.Get("DoctorRestartFailed")
        });
    });
}
