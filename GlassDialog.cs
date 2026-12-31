using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>A Yes / No question in the same frosted glass as Settings (replaces the grey Windows message box).</summary>
internal sealed class GlassDialog : Window
{
    private GlassDialog(string title, string message, bool defaultYes, string yes, string no)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        MinWidth = 340;
        MaxWidth = 460;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Dress(this);

        var text = new TextBlock { Text = message, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 22) };
        var yesButton = new Button { Content = yes, Padding = new(22, 7, 22, 7), MinWidth = 90, Margin = new(0, 0, 8, 0), IsDefault = defaultYes };
        var noButton = new Button { Content = no, Padding = new(22, 7, 22, 7), MinWidth = 90, IsCancel = true, IsDefault = !defaultYes };
        AutomationProperties.SetName(yesButton, yes);
        AutomationProperties.SetName(noButton, no);
        if (TryFindResource("SettingsButton") is Style style) { yesButton.Style = style; noButton.Style = style; }
        yesButton.Click += (_, _) => { DialogResult = true; };
        noButton.Click += (_, _) => { DialogResult = false; };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(yesButton);
        buttons.Children.Add(noButton);
        var panel = new StackPanel { Margin = new(26, 24, 26, 22) };
        panel.Children.Add(text);
        panel.Children.Add(buttons);
        Content = panel;
        AutomationProperties.SetName(this, title);
        Loaded += (_, _) => (defaultYes ? yesButton : noButton).Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right && (yesButton.IsKeyboardFocused || noButton.IsKeyboardFocused))
            { (yesButton.IsKeyboardFocused ? noButton : yesButton).Focus(); e.Handled = true; }
        };
    }

    /// <summary>The frosted glass of Settings, its controls and the reading direction, for a window built in code.</summary>
    internal static void Dress(Window window)
    {
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        window.SetResourceReference(BackgroundProperty, "SettingsBackground");
        window.SetResourceReference(ForegroundProperty, "TextPrimary");
        window.SetResourceReference(FontFamilyProperty, "InterfaceFont");
        window.SetBinding(FlowDirectionProperty, new System.Windows.Data.Binding(nameof(UiText.FlowDirection)) { Source = UiText.Current });
        window.SourceInitialized += (_, _) =>
        {
            if (SettingsBackdrop.TryEnable(window, ThemeManager.CurrentTheme) && Application.Current.Resources.Contains("SettingsGlassMaterial"))
                window.SetResourceReference(BackgroundProperty, "SettingsGlassMaterial");
        };
    }

    /// <summary>Asks the question; "No" is the default so Enter never confirms by accident unless <paramref name="defaultYes"/> is set.</summary>
    internal static bool Confirm(string title, string message, string yes, string no, bool defaultYes = false, Window? owner = null) =>
        new GlassDialog(title, message, defaultYes, yes, no).Ask(owner);

    /// <summary>A question about a command line, which is shown under the message; "No" is the default.</summary>
    internal static bool ConfirmCommand(string title, string message, string command, string yes, string no, Window? owner = null) =>
        BuildCommand(title, message, command, yes, no).Dialog.Ask(owner);

    /// <summary>The command question, not shown yet (tests look at it without a window on screen).</summary>
    internal static (GlassDialog Dialog, TextBox Command) BuildCommand(string title, string message, string command, string yes, string no)
    {
        var dialog = new GlassDialog(title, message, false, yes, no);
        var panel = (StackPanel)dialog.Content;
        // Left to right in every language: a path read right to left is not the path. A text box, so it can be selected and copied.
        // Two Arabic or Hebrew parts of a path would still swap places; a left-to-right mark after each backslash keeps them in order.
        var shown = command.Any(c => c >= '\u0590') ? command.Replace("\\", "\\\u200E") : command;
        var box = new TextBox
        {
            Text = shown, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.LeftToRight,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"), Margin = new(0, -8, 0, 22)
        };
        AutomationProperties.SetName(box, command);
        panel.Children.Insert(1, box);
        return (dialog, box);
    }

    /// <summary>One line of text: null when the person cancels.</summary>
    internal static string? AskText(string title, string message, string value, string yes, string no)
    {
        var (dialog, box) = BuildText(title, message, value, yes, no);
        return dialog.Ask(null) ? box.Text : null;
    }

    /// <summary>The text question, not shown yet (tests look at it without a window on screen).</summary>
    internal static (GlassDialog Dialog, TextBox Text) BuildText(string title, string message, string value, string yes, string no)
    {
        var dialog = new GlassDialog(title, message, true, yes, no);
        var box = new TextBox { Text = value, Margin = new(0, -8, 0, 22), MaxLength = 400 };
        AutomationProperties.SetName(box, message);
        ((StackPanel)dialog.Content).Children.Insert(1, box);
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return (dialog, box);
    }

    private bool Ask(Window? owner)
    {
        if (owner?.IsVisible == true) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        return ShowDialog() == true;
    }

    /// <summary>
    /// A question that answers itself with "no": it counts <paramref name="seconds"/> down and closes at the end, or as soon as
    /// <paramref name="over"/> says there is nothing left to ask. Enter and Esc answer "no" too. A screen reader hears the limit with
    /// the focused "no" button and once more near the end.
    /// </summary>
    internal static bool ConfirmWithin(string title, Func<int, string> message, int seconds, Func<bool> over, string yes, string no)
    {
        var (dialog, tick) = BuildCountdown(title, message, seconds, over, yes, no);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => tick();
        timer.Start();
        try { return dialog.ShowDialog() == true; }
        finally { timer.Stop(); }
    }

    private const int WarnAt = 5;

    /// <summary>The counting question, not shown yet, and what one second does to it.</summary>
    internal static (GlassDialog Dialog, Action Tick) BuildCountdown(string title, Func<int, string> message, int seconds, Func<bool> over,
        string yes, string no)
    {
        var dialog = new GlassDialog(title, message(seconds), false, yes, no);
        var text = (TextBlock)((StackPanel)dialog.Content).Children[0];
        var noButton = ((StackPanel)((StackPanel)dialog.Content).Children[1]).Children[1];
        AutomationProperties.SetHelpText(noButton, message(seconds));
        var left = seconds;
        return (dialog, () =>
        {
            if (--left <= 0 || over()) dialog.Close();
            else if (left == WarnAt) ScreenReader.Announce(text, message(left), polite: true); // once: every second would flood
            else text.Text = message(left);
        });
    }

    internal static (bool Startup, bool ReplaceTaskbar) InstallOptions()
    {
        var (dialog, startup, taskbar) = BuildInstallOptions();
        return dialog.ShowDialog() == true ? (startup.IsChecked == true, taskbar.IsChecked == true) : (false, false);
    }

    /// <summary>The first-run question, not shown yet (tests look at it without a window on screen).</summary>
    internal static (GlassDialog Dialog, CheckBox Startup, CheckBox Taskbar) BuildInstallOptions()
    {
        var dialog = new GlassDialog(UiText.Get("InstallOptions"), UiText.Get("InstallOptionsMessage"), true,
            UiText.Get("ClickOk"), UiText.Get("WifiCancel"));
        var panel = (StackPanel)dialog.Content;
        var startup = Option("InstallStartup");
        var taskbar = Option("InstallTaskbar");
        panel.Children.Insert(1, startup);
        panel.Children.Insert(2, taskbar);
        return (dialog, startup, taskbar);

        static CheckBox Option(string key)
        {
            var label = UiText.Get(key);
            var control = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap },
                IsChecked = true, Margin = new(0, 0, 0, 12) };
            AutomationProperties.SetName(control, label);
            return control;
        }
    }
}
