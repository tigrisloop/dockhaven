using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;
using Dockhaven.Widgets;
using Windows.Media.Ocr;

namespace Dockhaven;

/// <summary>Settings: the screenshot history switch, off at first, its one-click clear, and the way to a missing OCR language.</summary>
public partial class SettingsWindow
{
    private const string LanguageSettings = "ms-settings:regionlanguage";

    private void BuildCaptureHistoryPanel(StackPanel panel)
    {
        var show = CaptureHistoryControls(panel, () => _preferences.Current.CaptureHistory ?? new(),
            change => SaveFeature(s => s with { CaptureHistory = change(s.CaptureHistory ?? new()).Clean() }),
            (text, error) => ShowResult(text, error: error), CaptureHistory.Shared,
            () => OcrEngine.AvailableRecognizerLanguages.Count > 0,
            target => { if (ShortcutPolicy.Allowed(target)) Ui.TryOpen(target); });
        show();
        OnFeatureRefresh(show);
    }

    /// <summary>The controls, apart from the window so a test can use them; the returned action shows what is saved.</summary>
    internal static Action CaptureHistoryControls(StackPanel panel, Func<CaptureHistorySettings> now,
        Action<Func<CaptureHistorySettings, CaptureHistorySettings>> save, Action<string, bool> say, CaptureHistory history,
        Func<bool> readable, Action<string> open)
    {
        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("CaptureHistorySwitch"));
        DockPanel.SetDock(on, Dock.Right);
        var label = new TextBlock { Text = UiText.Get("CaptureHistorySwitch") };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, label } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);

        var about = UiText.Format("CaptureHistoryHelp", CaptureHistory.MaxCount, CaptureHistory.MaxBytes / (1024 * 1024));
        AutomationProperties.SetHelpText(on, about);
        panel.Children.Add(Note(about));

        var clear = Button("CaptureHistoryClear", () =>
        {
            var cleared = history.Clear();
            say(UiText.Get(cleared ? "CaptureHistoryCleared" : "CaptureHistoryClearFailed"), !cleared);
        });
        panel.Children.Add(clear);

        var language = new StackPanel();
        language.Children.Add(Note(UiText.Get("CaptureHistoryNoLanguage")));
        language.Children.Add(Button("CaptureHistoryLanguages", () => open(LanguageSettings)));
        panel.Children.Add(language);

        on.Checked += (_, _) => save(s => s with { Enabled = true });
        on.Unchecked += (_, _) => save(s => s with { Enabled = false });
        return () =>
        {
            on.IsChecked = now().Enabled;
            language.Visibility = readable() ? Visibility.Collapsed : Visibility.Visible;
        };

        static TextBlock Note(string text)
        {
            var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 8) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            return note;
        }

        static Button Button(string key, Action click)
        {
            var button = new Button { Content = UiText.Get(key), HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(button, UiText.Get(key));
            button.Click += (_, _) => click();
            return button;
        }
    }
}
