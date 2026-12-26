using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Services;
using Dockhaven.Widgets;

namespace Dockhaven;

internal static class DiagnosticReport
{
    private static string ConsentPath => Path.Combine(App.DataDirectory, "diagnostics-enabled");
    private static string CrashPath => Path.Combine(App.DataDirectory, "diagnostic-crash");
    private const string IssueUrl = "https://github.com/tigrisloop/dockhaven/issues/new";

    internal static void Capture(Exception exception)
    {
        try
        {
            if (File.Exists(ConsentPath))
                File.WriteAllText(CrashPath, exception.HResult.ToString("X8", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static string? ReadCrash(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            Span<char> data = stackalloc char[9];
            if (reader.ReadBlock(data) == 8 && uint.TryParse(data[..8],
                NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                return $"0x{code:X8}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    internal static string DraftBody(string? crash, string? hang = null) =>
        $"### What happened?\n\n\n### Steps to reproduce\n\n\n### Diagnostics\n- Dockhaven: {AboutWindow.Version}\n- Windows build: {Environment.OSVersion.Version.Build}"
        + (crash is null ? "" : $"\n- Last captured crash code: {crash}")
        + (hang is null ? "" : $"\n- Last UI hang: {hang}");

    internal static void Show(App app, Window? owner = null)
    {
        var hang = UiWatchdog.LastHang(Path.Combine(App.DataDirectory, "app.log"));
        var panel = new StackPanel { Margin = new Thickness(20) };
        var window = new Window
        {
            Title = app.T("Report an issue", "الإبلاغ عن مشكلة"), Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Width = 560, MaxHeight = SystemParameters.WorkArea.Height,
            SizeToContent = SizeToContent.Height, ShowInTaskbar = owner is null,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner
        };
        panel.Children.Add(new TextBlock
        {
            Text = app.T("Review the draft before opening GitHub. GitHub issues are public. Submit the issue yourself when ready.",
                "راجع المسودة قبل فتح GitHub. البلاغات عامة. أرسل البلاغ بنفسك عندما تكون جاهزًا."),
            TextWrapping = TextWrapping.Wrap
        });
        var consent = new CheckBox
        {
            Content = app.T("Save the last crash code on this device", "حفظ رمز آخر تعطل على هذا الجهاز"),
            IsChecked = File.Exists(ConsentPath), Margin = new Thickness(0, 12, 0, 8)
        };
        var include = new CheckBox
        {
            Content = app.T("Include the saved crash code in this draft", "تضمين رمز التعطل المحفوظ في هذه المسودة"),
            IsEnabled = consent.IsChecked == true && ReadCrash(CrashPath) is not null
        };
        var preview = new TextBox
        {
            Text = DraftBody(null, hang), IsReadOnly = true, AcceptsReturn = true, Height = 170,
            Margin = new Thickness(0, 12, 0, 12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        AutomationProperties.SetName(preview, app.T("GitHub issue draft", "مسودة بلاغ GitHub"));
        include.Click += (_, _) => preview.Text = DraftBody(include.IsChecked == true ? ReadCrash(CrashPath) : null, hang);
        consent.Click += (_, _) =>
        {
            try
            {
                if (consent.IsChecked == true)
                {
                    Directory.CreateDirectory(App.DataDirectory);
                    File.WriteAllText(ConsentPath, "");
                    include.IsEnabled = ReadCrash(CrashPath) is not null;
                }
                else
                {
                    File.Delete(ConsentPath);
                    File.Delete(CrashPath);
                    include.IsChecked = include.IsEnabled = false;
                    preview.Text = DraftBody(null, hang);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                consent.IsChecked = File.Exists(ConsentPath);
                include.IsEnabled = consent.IsChecked == true && ReadCrash(CrashPath) is not null;
                if (!include.IsEnabled) { include.IsChecked = false; preview.Text = DraftBody(null, hang); }
                MessageBox.Show(window, app.T("Could not update local diagnostics.", "تعذر تحديث إعدادات التشخيص المحلي."), window.Title);
            }
        };
        panel.Children.Add(consent);
        panel.Children.Add(include);
        panel.Children.Add(preview);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var open = new Button { Content = app.T("Open GitHub draft", "فتح مسودة GitHub"), Padding = new Thickness(12, 5, 12, 5) };
        open.Click += (_, _) => Ui.Open(IssueUrl + "?body=" + Uri.EscapeDataString(preview.Text));
        actions.Children.Add(open);
        actions.Children.Add(new Button
        {
            Content = app.T("Close", "إغلاق"), IsCancel = true, Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(12, 5, 12, 5)
        });
        panel.Children.Add(actions);
        window.ShowDialog();
    }
}
