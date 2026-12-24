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
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Dockhaven;component/Design/SettingsControls.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "SettingsBackground");
        SetResourceReference(ForegroundProperty, "TextPrimary");
        SetResourceReference(FontFamilyProperty, "InterfaceFont");
        SetBinding(FlowDirectionProperty, new System.Windows.Data.Binding(nameof(UiText.FlowDirection)) { Source = UiText.Current });
        SourceInitialized += (_, _) =>
        {
            if (SettingsBackdrop.TryEnable(this, ThemeManager.CurrentTheme) && Application.Current.Resources.Contains("SettingsGlassMaterial"))
                SetResourceReference(BackgroundProperty, "SettingsGlassMaterial");
        };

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

    /// <summary>Asks the question; "No" is the default so Enter never confirms by accident unless <paramref name="defaultYes"/> is set.</summary>
    internal static bool Confirm(string title, string message, string yes, string no, bool defaultYes = false, Window? owner = null)
    {
        var dialog = new GlassDialog(title, message, defaultYes, yes, no);
        if (owner?.IsVisible == true) { dialog.Owner = owner; dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        return dialog.ShowDialog() == true;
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
