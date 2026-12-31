using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Settings: the theme gallery. Nothing is asked of the network until "Show themes" or "Install" is pressed.</summary>
public partial class SettingsWindow
{
    private static HttpMessageHandler? _galleryWeb;
    private Func<ThemeGallery>? _gallery = null;                                       // a stand-in in tests
    private Func<ThemeFile, Func<DockSettings, DockSettings>, bool>? _tryGallery = null; // a stand-in in tests
    private CancellationTokenSource? _galleryRequest;   // the request under way, if any
    private bool _galleryWatched;

    private ThemeGallery Gallery() => _gallery?.Invoke() ?? new ThemeGallery(
        _galleryWeb ??= new SocketsHttpHandler { UseCookies = false }, Path.Combine(App.DataDirectory, "gallery-download"));

    /// <summary>A new request with its own cancellation. An answer must never land on a page the person has left: a theme would
    /// change the dock unasked, or with no window left to undo it.</summary>
    private CancellationToken StartGalleryRequest()
    {
        if (!_galleryWatched)
        {
            _galleryWatched = true;
            Closed += (_, _) => CancelGalleryRequest();
            SettingsTabs.SelectionChanged += (_, e) =>
            {
                if (e.OriginalSource == SettingsTabs && SettingsTabs.SelectedItem != DockExtrasTab) CancelGalleryRequest();
            };
        }
        return (_galleryRequest = new()).Token;
    }

    private void CancelGalleryRequest()
    {
        var request = _galleryRequest;
        _galleryRequest = null;
        request?.Cancel();
    }

    private bool TryGalleryTheme(ThemeFile file, Func<DockSettings, DockSettings> keeping)
    {
        if (!TryTheme(file, keeping)) return false;
        SettingsTabs.SelectedItem = AppearanceTab;   // Keep and Undo stand there, as for an import by hand
        Dispatcher.BeginInvoke(() =>
        {
            ThemePreviewBar.BringIntoView();
            ThemeKeepButton.Focus();
        }, DispatcherPriority.Loaded);
        return true;
    }

    private void BuildThemeGalleryPanel(StackPanel panel)
    {
        CancelGalleryRequest();   // built again (another language): what was asked for the old page is dropped
        var seen = _preferences.Current.ThemeGallery?.Address ?? "";
        var box = new TextBox { Name = "ThemeGalleryAddress", Text = seen, MaxLength = 500, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 4, 0, 0) };
        box.SetResourceReference(StyleProperty, "SettingsTextBox");
        AutomationProperties.SetName(box, UiText.Get("ThemeGalleryAddress"));
        AutomationProperties.SetHelpText(box, UiText.Get("ThemeGalleryHelp"));
        var show = GalleryButton("ThemeGalleryShow", null);
        show.Margin = new Thickness(0, 8, 0, 0);
        show.Name = "ThemeGalleryShow";
        show.IsEnabled = seen.Length > 0;
        var status = HolidayStatus();   // a line a screen reader speaks when it changes
        status.Name = "ThemeGalleryStatus";
        var list = new StackPanel { Name = "ThemeGalleryList" };
        var mine = new StackPanel { Name = "ThemeGalleryMine" };

        var label = new TextBlock { Text = UiText.Get("ThemeGalleryAddress") };
        label.SetResourceReference(StyleProperty, "SettingsRowLabel");
        foreach (var element in new UIElement[] { label, box, GalleryNote(UiText.Get("ThemeGalleryHelp")), show, status, list, mine })
            panel.Children.Add(element);

        GalleryIndex? index = null;
        string? drawn = null;

        void Draw()
        {
            var settings = _preferences.Current;
            // Drawn again only when something shown here changed: a new row would lose the keyboard focus.
            var now = string.Join('|', (settings.CustomThemes ?? []).Select(theme => theme.Id)) + "/"
                + string.Join('|', settings.ThemeGallery?.Installed ?? []) + "/" + index?.GetHashCode();
            if (now == drawn) return;
            drawn = now;

            list.Children.Clear();
            foreach (var entry in index?.Themes ?? [])
            {
                var state = ThemeGallery.StateOf(settings, entry);
                var detail = new List<string>();
                if (entry.Author.Length > 0) detail.Add(UiText.Format("ThemeGalleryBy", entry.Author));
                detail.Add(UiText.Format("ThemeGalleryHost", entry.Download.IdnHost));
                Button? button = null;
                if (state == GalleryState.Installed) detail.Add(UiText.Get("ThemeGalleryHave"));
                else
                {
                    button = GalleryButton(state == GalleryState.Update ? "ThemeGalleryUpdate" : "ThemeGalleryInstall", entry.Name);
                    button.Click += (_, _) => Install(entry);
                }
                list.Children.Add(GalleryRow(entry.Name, string.Join(" · ", detail), button));
            }

            mine.Children.Clear();
            var installed = ThemeGallery.Installed(settings);
            if (installed.Count == 0) return;
            mine.Children.Add(GalleryNote(UiText.Get("ThemeGalleryMine")));
            foreach (var (record, theme) in installed)
            {
                var remove = GalleryButton("ThemeGalleryUninstall", theme.Name);
                remove.Click += (_, _) =>
                {
                    EndTrying();
                    SaveFeature(s => ThemeGallery.Uninstall(s, record.Id));
                    RebuildStylePicker();
                    Draw();
                    (show.IsEnabled ? (UIElement)show : box).Focus();   // its row is gone
                };
                mine.Children.Add(GalleryRow(theme.Name, "", remove));
            }
        }

        bool SaveAddress()
        {
            var text = box.Text.Trim();
            if (text.Length > 0 && ThemeGallery.AddressOf(text) is null)
            {
                Say(status, UiText.Get("ThemeGalleryBadAddress"));
                return false;
            }
            seen = text;   // before saving: the refresh that follows leaves the box alone
            if (text != (_preferences.Current.ThemeGallery?.Address ?? ""))
                SaveFeature(s => s with { ThemeGallery = ((s.ThemeGallery ?? new()) with { Address = text }).Clean() });
            return true;
        }

        async void Show()
        {
            if (_galleryRequest is not null || !SaveAddress() || ThemeGallery.AddressOf(box.Text) is not { } address) return;
            index = null;
            Draw();
            Say(status, UiText.Get("ThemeGalleryLoading"));
            var request = StartGalleryRequest();
            request.Register(() => Say(status, ""));
            var (loaded, problem) = await Gallery().LoadAsync(address, request);
            if (request.IsCancellationRequested) return;
            _galleryRequest = null;
            if (loaded is null) { Say(status, problem!.Message); return; }
            index = loaded;
            var said = loaded.Themes.Count == 0 ? UiText.Get("ThemeGalleryEmpty") : UiText.Format("ThemeGalleryFrom", address.IdnHost);
            if (loaded.Skipped > 0) said += " " + UiText.Format("ThemeGallerySkipped", loaded.Skipped);
            Say(status, said);
            Draw();
        }

        async void Install(GalleryEntry entry)
        {
            if (_galleryRequest is not null) return;
            Say(status, UiText.Get("ThemeGalleryLoading"));
            var request = StartGalleryRequest();
            request.Register(() => Say(status, ""));
            var (file, problem) = await Gallery().DownloadAsync(entry, request);
            if (request.IsCancellationRequested) return;
            _galleryRequest = null;
            if (file is null) { Say(status, problem!.Message); return; }
            Say(status, "");
            (_tryGallery ?? TryGalleryTheme)(file, saved => ThemeGallery.Keep(saved, entry, file));
        }

        box.TextChanged += (_, _) =>
        {
            CancelGalleryRequest();
            show.IsEnabled = box.Text.Trim().Length > 0;
            index = null;
            Say(status, "");
            Draw();
        };
        box.LostKeyboardFocus += (_, _) => SaveAddress();
        show.Click += (_, _) => Show();
        Draw();
        OnFeatureRefresh(() =>
        {
            var saved = _preferences.Current.ThemeGallery?.Address ?? "";
            if (saved != seen) box.Text = seen = saved;   // only a change from elsewhere: what is being typed stays
            Draw();
        });
    }

    private Button GalleryButton(string key, string? of)
    {
        var button = new Button { Content = UiText.Get(key), HorizontalAlignment = HorizontalAlignment.Left, Padding = new(16, 6, 16, 6), Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        button.SetResourceReference(StyleProperty, "SettingsButton");
        AutomationProperties.SetName(button, of is null ? UiText.Get(key) : UiText.Get(key) + ": " + of);
        return button;
    }

    private static TextBlock GalleryNote(string text)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        note.SetResourceReference(ForegroundProperty, "TextSecondary");
        return note;
    }

    private static Border GalleryRow(string name, string detail, Button? button)
    {
        var content = new DockPanel();
        if (button is not null)
        {
            DockPanel.SetDock(button, Dock.Right);
            content.Children.Add(button);
        }
        var title = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap };
        title.SetResourceReference(ForegroundProperty, "TextPrimary");
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title } };
        if (detail.Length > 0)
        {
            var more = GalleryNote(detail);
            more.Margin = new Thickness(0, 2, 0, 0);
            lines.Children.Add(more);
        }
        content.Children.Add(lines);
        var row = new Border { Child = content };
        row.SetResourceReference(StyleProperty, "SettingsRow");
        return row;
    }
}
