using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Dockhaven.Services;

internal static class DockUtilities
{
    internal static void AddTo(ItemCollection items, App app, Window owner)
    {
        Add(UiText.Get("StorageTitle"), StorageWindow.Open);
        Add(app.T("Monitor brightness", "سطوع الشاشات"), () => ShowBrightness(app, owner));
        Add(app.T("App audio outputs", "أجهزة إخراج التطبيقات"), () => Dockhaven.Widgets.Ui.Open("ms-settings:apps-volume"));
        Add(app.T("App updates (WinGet)", "تحديثات التطبيقات (WinGet)"), () => ShowUpdates(app, owner));

        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => action();
            items.Add(item);
        }
    }

    private static Window Panel(App app, Window owner, string title, double width, double height, FrameworkElement content) =>
        new()
        {
            Owner = owner, Title = title, Width = width, Height = height, Content = content, ShowInTaskbar = false,
            FlowDirection = app.Prefs.Arabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            FontFamily = owner.FontFamily, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };

    private static void ShowBrightness(App app, Window owner)
    {
        var list = new StackPanel { Margin = new Thickness(16) };
        var window = Panel(app, owner, app.T("Monitor brightness", "سطوع الشاشات"), 400, 340,
            new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        list.Children.Add(new TextBlock { Text = app.T("Reading displays…", "جارٍ قراءة الشاشات…") });
        window.Loaded += async (_, _) =>
        {
            var displays = Displays.Read();
            var controls = await Task.Run(() => MonitorBrightness.Read(displays));
            if (!window.IsVisible) return;
            list.Children.Clear();
            foreach (var control in controls)
            {
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
                var title = new TextBlock { Text = control.Name };
                var slider = new Slider { Minimum = 0, Maximum = 100, Value = control.Percent, TickFrequency = 1, IsSnapToTickEnabled = true };
                var apply = new Button { Content = app.T("Apply brightness", "تطبيق السطوع") };
                var status = new TextBlock();
                apply.Click += async (_, _) =>
                {
                    apply.IsEnabled = false;
                    var value = (int)slider.Value;
                    var ok = await Task.Run(() => MonitorBrightness.Set(control, value));
                    status.Text = ok ? app.T("Applied", "تم التطبيق") : app.T("Display did not accept the change.", "تعذّر تغيير سطوع الشاشة.");
                    apply.IsEnabled = true;
                };
                row.Children.Add(title);
                row.Children.Add(slider);
                row.Children.Add(apply);
                row.Children.Add(status);
                list.Children.Add(row);
            }
            if (controls.Count == 0)
                list.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = app.T(
                    "No brightness controls detected. Enable DDC/CI on external monitors and check the connection.", "لم يُعثر على عناصر تحكم بالسطوع. فعّل DDC/CI على الشاشات الخارجية وتحقق من التوصيل.") });
        };
        window.Show();
    }

    internal sealed record Update(string Name, string Id, string Installed, string Available, string Source);

    // shortcut: WinGet emits a table; switch to structured enumeration when the CLI offers it.
    internal static Update[] ReadUpdates(string output)
    {
        var rows = Regex.Replace(output, @"\x1B\[[0-?]*[ -/]*[@-~]", "").Split('\n');
        var separator = Array.FindIndex(rows, row => Regex.IsMatch(row.Trim(), @"^-{5,}$"));
        if (separator < 1) return [];
        var columns = Regex.Split(rows[separator - 1].Trim(), @"\s{2,}").Length;
        if (columns is not (4 or 5)) return [];
        var pattern = @"^(?<name>.+?)\s+(?<id>[A-Za-z0-9][A-Za-z0-9._+\-]{0,127})\s+(?<installed>\S+)\s+(?<available>\S+)"
            + (columns == 5 ? @"\s+(?<source>[A-Za-z0-9._\-]+)" : "") + "$";
        return rows.Skip(separator + 1).TakeWhile(row => row.Contains("  "))
            .Select(row => Regex.Match(row.Trim(), pattern))
            .Where(row => row.Success)
            .Select(row => new Update(row.Groups["name"].Value, row.Groups["id"].Value,
                row.Groups["installed"].Value, row.Groups["available"].Value, row.Groups["source"].Value))
            .DistinctBy(update => (update.Id, update.Source)).ToArray();
    }

    private static void ShowUpdates(App app, Window owner)
    {
        var list = new StackPanel();
        var selected = new HashSet<Update>();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        var refresh = new Button { Content = app.T("Check updates", "البحث عن تحديثات"), Margin = new Thickness(0, 0, 8, 0) };
        var install = new Button { Content = app.T("Update selected apps", "تحديث التطبيقات المحددة"), IsEnabled = false };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(refresh);
        buttons.Children.Add(install);
        var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(buttons);
        footer.Children.Add(new ScrollViewer { Content = status, MaxHeight = 110, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        DockPanel.SetDock(footer, Dock.Bottom);
        var root = new DockPanel { Margin = new Thickness(12) };
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var window = Panel(app, owner, app.T("App updates", "تحديثات التطبيقات"), 710, 450, root);
        var listing = new CancellationTokenSource();
        var busy = false;
        window.Closed += (_, _) => listing.Cancel();
        window.Closing += (_, e) => e.Cancel = busy;

        async Task Check()
        {
            list.Children.Clear();
            selected.Clear();
            refresh.IsEnabled = install.IsEnabled = false;
            status.Text = app.T("Checking for updates…", "جارٍ البحث عن تحديثات…");
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(listing.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(55));
                var (code, output) = await RunWinGet(["upgrade", "--disable-interactivity"], timeout.Token);
                if (!window.IsVisible) return;
                var updates = ReadUpdates(output);
                foreach (var update in updates)
                {
                    var box = new CheckBox
                    {
                        Content = $"{update.Name}  ·  {update.Installed} → {update.Available}",
                        ToolTip = update.Id, Margin = new Thickness(0, 4, 0, 4)
                    };
                    box.Checked += (_, _) => { selected.Add(update); install.IsEnabled = true; };
                    box.Unchecked += (_, _) => { selected.Remove(update); install.IsEnabled = selected.Count > 0; };
                    list.Children.Add(box);
                }
                status.Text = updates.Length > 0 ? "" : code == 0
                    ? app.T("No app updates found.", "لم يُعثر على تحديثات للتطبيقات.")
                    : output.Trim();
            }
            catch (OperationCanceledException)
            {
                status.Text = app.T("WinGet timed out.", "انتهت مهلة WinGet.");
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                status.Text = app.T("WinGet could not be opened. Check Windows App Installer.", "تعذّر فتح WinGet. تحقق من مثبّت التطبيقات في Windows.");
            }
            finally { refresh.IsEnabled = true; }
        }

        refresh.Click += async (_, _) => await Check();
        install.Click += async (_, _) =>
        {
            var batch = selected.ToArray();
            if (busy || batch.Length == 0) return;
            busy = true;
            refresh.IsEnabled = install.IsEnabled = list.IsEnabled = false;
            var results = new List<string>();
            try
            {
                foreach (var update in batch)
                {
                    status.Text = $"{app.T("Updating", "جارٍ التحديث")}: {update.Name}";
                    var args = new List<string> { "upgrade", "--id", update.Id, "--exact", "--disable-interactivity" };
                    if (update.Source.Length > 0) args.AddRange(["--source", update.Source]);
                    try
                    {
                        var (code, output) = await RunWinGet(args, CancellationToken.None);
                        results.Add($"{update.Name}: {(code == 0 ? app.T("Updated", "تم التحديث") : $"0x{code:X8} {output.Trim().Split('\n').LastOrDefault()?.Trim()}")}");
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                    {
                        results.Add($"{update.Name}: {ex.Message}");
                    }
                }
                await Check();
                status.Text = string.Join(Environment.NewLine, results);
            }
            finally { busy = false; list.IsEnabled = true; }
        };
        window.Loaded += async (_, _) => await Check();
        window.Show();
    }

    private static async Task<(int Code, string Output)> RunWinGet(IEnumerable<string> args, CancellationToken token)
    {
        var start = new ProcessStartInfo("winget.exe")
        {
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("WinGet did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(); }
            catch (InvalidOperationException) { }
            throw;
        }
        return (process.ExitCode, await output + Environment.NewLine + await errors);
    }
}
