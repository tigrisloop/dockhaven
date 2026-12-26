using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: "Text snippets": the switch, the snippets themselves, import and export, and the excluded programs.</summary>
public partial class SettingsWindow
{
    private void BuildSnippetsPanel(StackPanel panel)
    {
        var show = SnippetControls(panel, SnippetStore.Shared, () => _preferences.Current.Snippets ?? new(),
            change => SaveFeature(s => s with { Snippets = change(s.Snippets ?? new()).Clean() }),
            (text, error) => ShowResult(text, error),
            export =>
            {
                var filter = $"{UiText.Get("SnippetsFile")} (*.json)|*.json";
                Microsoft.Win32.FileDialog dialog = export
                    ? new Microsoft.Win32.SaveFileDialog { Filter = filter, FileName = "snippets.json", DefaultExt = ".json", AddExtension = true }
                    : new Microsoft.Win32.OpenFileDialog { Filter = filter, CheckFileExists = true };
                return dialog.ShowDialog(this) == true ? dialog.FileName : null;
            });
        OnFeatureRefresh(show);
    }

    /// <summary>Builds the controls and returns what sets them again after a change made elsewhere.</summary>
    /// <param name="pick">Asks for a file, to export to (true) or import from; null when the person cancels.</param>
    internal static Action SnippetControls(StackPanel panel, SnippetStore store, Func<SnippetsSettings> now,
        Action<Func<SnippetsSettings, SnippetsSettings>> save, Action<string, bool> say, Func<bool, string?> pick)
    {
        var on = new CheckBox();
        on.SetResourceReference(StyleProperty, "SettingsSwitch");
        AutomationProperties.SetName(on, UiText.Get("SnippetsSwitch"));
        AutomationProperties.SetHelpText(on, UiText.Get("SnippetsHelp"));
        DockPanel.SetDock(on, Dock.Right);
        // Not Click: Narrator's toggle does not raise it.
        on.Checked += (_, _) => { if (!now().Enabled) save(s => s with { Enabled = true }); };
        on.Unchecked += (_, _) => { if (now().Enabled) save(s => s with { Enabled = false }); };
        var switchLabel = new TextBlock { Text = UiText.Get("SnippetsSwitch") };
        switchLabel.SetResourceReference(StyleProperty, "SettingsRowLabel");
        var row = new Border { Child = new DockPanel { Children = { on, switchLabel } } };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        panel.Children.Add(row);
        panel.Children.Add(Note("SnippetsHelp"));
        panel.Children.Add(Note("SnippetsPrivacy"));

        // Each row starts with its keyword, which reads from the left in every language.
        var list = new ListBox { MaxHeight = 160, Margin = new Thickness(0, 10, 0, 0), FlowDirection = FlowDirection.LeftToRight };
        AutomationProperties.SetName(list, UiText.Get("SnippetsList"));
        list.SetResourceReference(BackgroundProperty, "SettingsControl");
        list.SetResourceReference(ForegroundProperty, "TextPrimary");
        list.SetResourceReference(BorderBrushProperty, "MenuDivider");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled); // a long row is trimmed, not scrolled
        panel.Children.Add(list);

        // A keyword such as ";addr" reads from the left in every language.
        var keyword = Box("SnippetsKeyword", new TextBox { MaxLength = SnippetRules.MaxKeyword, FlowDirection = FlowDirection.LeftToRight });
        var text = Box("SnippetsText", new TextBox
        {
            MaxLength = SnippetRules.MaxText, AcceptsReturn = true, MinLines = 4, MaxLines = 8, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        // The text reads in its own direction, whatever the language of the window.
        text.TextChanged += (_, _) =>
        {
            if (text.Text.Length == 0) text.ClearValue(FlowDirectionProperty);
            else text.FlowDirection = Services.Ai.AskAi.IsRightToLeft(text.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        };
        panel.Children.Add(Note("SnippetsPlaceholders"));

        Snippet? Chosen() => (list.SelectedItem as ListBoxItem)?.Tag as Snippet;

        void Fill()
        {
            list.Items.Clear();
            foreach (var snippet in store.All)
            {
                // The marks keep a right-to-left keyword and text from trading places around the dash.
                var line = snippet.Keyword + "\u200E  —  \u200E" + snippet.Text.ReplaceLineEndings(" ");
                var item = new ListBoxItem { Content = new TextBlock { Text = line, TextTrimming = TextTrimming.CharacterEllipsis }, Tag = snippet };
                AutomationProperties.SetName(item, snippet.Keyword);
                list.Items.Add(item);
            }
            list.Visibility = list.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void Clear()
        {
            list.SelectedIndex = -1;
            keyword.Text = text.Text = "";
        }

        list.SelectionChanged += (_, e) =>
        {
            e.Handled = true; // the tabs listen for the same event
            if (Chosen() is not { } snippet) return;
            keyword.Text = snippet.Keyword;
            text.Text = snippet.Text;
        };

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Add(string key, Action click)
        {
            var button = new Button { Content = UiText.Get(key), Margin = new Thickness(0, 0, 8, 8) };
            AutomationProperties.SetName(button, UiText.Get(key));
            button.Click += (_, _) => click();
            buttons.Children.Add(button);
        }

        Add("SnippetsSave", () =>
        {
            var all = store.All.ToList();
            var at = Chosen() is { } chosen ? all.IndexOf(chosen) : -1;
            var snippet = new Snippet(keyword.Text, text.Text);
            if (SnippetRules.Problem(snippet, all.Where((_, i) => i != at).ToList()) is { } problem)
            {
                say(UiText.Get(problem), true);
                return;
            }
            if (at < 0) all.Add(snippet);
            else all[at] = snippet;
            if (!store.Save(all))
            {
                say(UiText.Get("SnippetsSaveFailed"), true);
                return;
            }
            Fill();
            Clear();
            say(UiText.Get("SnippetsSaved"), false); // replaces an old error, and Narrator hears it
        });
        Add("SnippetsNew", () =>
        {
            Clear();
            keyword.Focus();
        });
        Add("SnippetsDelete", () =>
        {
            if (Chosen() is not { } chosen) return;
            if (!store.Save(store.All.Where(snippet => snippet != chosen).ToList()))
            {
                say(UiText.Get("SnippetsSaveFailed"), true);
                return;
            }
            Fill();
            Clear();
            say(UiText.Get("SnippetsDeleted"), false);
        });
        Add("SnippetsImport", () =>
        {
            if (pick(false) is not { } file) return;
            if (store.Import(file) is not var (added, skipped))
            {
                say(UiText.Get("SnippetsImportFailed"), true);
                return;
            }
            Fill();
            say(UiText.Format("SnippetsImported", added, skipped), false);
        });
        Add("SnippetsExport", () =>
        {
            if (pick(true) is not { } file) return;
            var written = store.Export(file);
            say(UiText.Get(written ? "SnippetsExported" : "SnippetsSaveFailed"), !written);
        });
        panel.Children.Add(buttons);

        var excluded = Box("SnippetsExcluded", new TextBox { MaxLength = SnippetsSettings.MaxExcluded, FlowDirection = FlowDirection.LeftToRight });
        // Saved as it is typed: an exclusion must not be lost because the window was closed with the box still focused.
        excluded.TextChanged += (_, _) =>
        {
            var names = excluded.Text.Trim();
            if (names != now().ExcludedApps) save(s => s with { ExcludedApps = names });
        };

        void Show()
        {
            var settings = now();
            on.IsChecked = settings.Enabled;
            if (!excluded.IsKeyboardFocused) excluded.Text = settings.ExcludedApps;
        }
        Fill();
        Show();
        return Show;

        TextBlock Note(string key)
        {
            var note = new TextBlock { Text = UiText.Get(key), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            note.SetResourceReference(TextBlock.FontSizeProperty, "TextSizeCaption");
            return note;
        }

        TextBox Box(string key, TextBox box)
        {
            var label = new TextBlock { Text = UiText.Get(key), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 4) };
            AutomationProperties.SetName(box, UiText.Get(key));
            panel.Children.Add(label);
            panel.Children.Add(box);
            return box;
        }
    }
}
