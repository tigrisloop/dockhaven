using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>
/// The wallpaper library page of Settings → Live wallpaper: import (button or drag and drop), My videos / Favorites /
/// Recently used, the video's real details, one video per display with Fill, Fit or Span, Restore previous, playlists
/// and the displays Dockhaven remembers. The library only points at the user's files; nothing here downloads, copies or
/// deletes a video, and "Browse MotionBGS" only opens the site in the browser.
/// </summary>
internal sealed class WallpaperLibraryPanel : StackPanel
{
    private sealed record DisplayItem(string? Key, string Label, string Name, bool Primary)
    {
        public override string ToString() => Label;
    }

    private static readonly int[] IntervalMinutes = [1, 5, 10, 15, 30, 60, 180, 720, 1440];

    private readonly Window _owner;
    private readonly Func<Func<DockSettings, DockSettings>, bool> _commit;
    private readonly Func<DockSettings> _saved;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };
    private readonly StackPanel _list = new();
    private readonly StackPanel _playlists = new();
    private readonly StackPanel _remembered = new();
    private readonly TextBox _search = new() { MinWidth = 200, Margin = new Thickness(0, 0, 12, 0) };
    private readonly ComboBox _displayBox = new() { MinWidth = 220, Margin = new Thickness(0, 0, 12, 0) };
    private readonly ComboBox _fitBox = new() { MinWidth = 150 };
    private readonly Button _restore = new() { Margin = new Thickness(12, 0, 0, 0) };
    private IReadOnlyList<DisplayItem> _displays = [];
    private int _filter;
    private bool _building;

    private static WallpaperLibrary Library => WallpaperLibrary.Shared;
    private static string T(string key) => UiText.Get(key);

    internal WallpaperLibraryPanel(Window owner, Func<Func<DockSettings, DockSettings>, bool> commit, Func<DockSettings> saved)
    {
        _owner = owner;
        _commit = commit;
        _saved = saved;
        Background = Brushes.Transparent; // so a file dropped on the empty parts of the page lands here
        Build();
        // The words and the list of displays follow the language and plugging displays in or out.
        PropertyChangedEventHandler language = (_, _) => Dispatcher.BeginInvoke(Build);
        Action state = () => Dispatcher.BeginInvoke(() => { RefreshDisplays(); RefreshList(); RefreshRemembered(); });
        Loaded += (_, _) => { UiText.Current.PropertyChanged += language; LiveWallpaper.StateChanged += state; };
        Unloaded += (_, _) => { UiText.Current.PropertyChanged -= language; LiveWallpaper.StateChanged -= state; };
    }

    // ---- layout

    private void Build()
    {
        _building = true;
        // The long-lived controls move into the new layout: let go of the old one first (a control has one parent).
        foreach (var kept in new FrameworkElement[] { _status, _list, _playlists, _remembered, _search, _displayBox, _fitBox, _restore })
            if (kept.Parent is Panel old) old.Children.Remove(kept);
            else if (kept.Parent is Decorator decorator) decorator.Child = null;
        Children.Clear();
        Children.Add(Heading(T("WpSection")));
        Children.Add(Secondary(T("WpLibraryHelp"), new Thickness(0, -4, 0, 10)));
        if (Library.LoadError is not null)
            Children.Add(new TextBlock { Text = Library.LoadError, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) }.Themed(TextBlock.ForegroundProperty, "DangerText"));

        var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var import = new Button { Content = T("WpImport"), Margin = new Thickness(0, 0, 8, 4) };
        import.Click += (_, _) => PickAndImport();
        buttons.Children.Add(import);
        buttons.Children.Add(SiteButton("MotionBGS", T("WpBrowse"), "https://motionbgs.com/", ""));
        buttons.Children.Add(SiteButton("WallpapersWide", "WallpapersWide", "https://wallpaperswide.com/", ""));
        Children.Add(buttons);

        var drop = new Border { Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 10), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
        drop.SetResourceReference(Border.BorderBrushProperty, "MenuDivider");
        drop.Child = new TextBlock { Text = T("WpDrop"), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap }.Themed(TextBlock.ForegroundProperty, "TextSecondary");
        Children.Add(drop);
        Children.Add(_status);

        // Which display, which fit, and Restore previous.
        var target = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        target.Children.Add(Label(T("WpApplyTo")));
        _displayBox.SelectionChanged -= DisplayChosen;
        target.Children.Add(_displayBox);
        target.Children.Add(Label(T("WpFitLabel")));
        _fitBox.ItemsSource = new[] { T("WpFill"), T("WpFitOption"), T("WpSpan") };
        if (_fitBox.SelectedIndex < 0) _fitBox.SelectedIndex = 0;
        target.Children.Add(_fitBox);
        _restore.Content = T("WpRestore");
        _restore.Click -= RestoreClick;
        _restore.Click += RestoreClick;
        target.Children.Add(_restore);
        Children.Add(target);

        // Filters: all, favorites, recently used, plus a search box.
        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _search.Text = "";
        AutomationProperties.SetName(_search, T("WpSearch"));
        _search.ToolTip = T("WpSearch");
        _search.TextChanged -= SearchChanged;
        _search.TextChanged += SearchChanged;
        filters.Children.Add(_search);
        string[] names = [T("WpMyVideos"), T("WpFavorites"), T("WpRecent")];
        for (var i = 0; i < names.Length; i++)
        {
            var index = i;
            var chip = new RadioButton { Content = names[i], GroupName = "WallpaperLibraryFilter", IsChecked = _filter == i, Margin = new Thickness(0, 0, 6, 4) };
            chip.SetResourceReference(StyleProperty, "SettingsChoice");
            chip.Checked += (_, _) => { _filter = index; RefreshList(); };
            filters.Children.Add(chip);
        }
        Children.Add(filters);
        Children.Add(_list);

        Children.Add(Heading(T("WpPlaylists"), 18));
        Children.Add(_playlists);
        var add = new Button { Content = T("WpPlaylistNew"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 12) };
        add.Click += (_, _) => NewPlaylist();
        Children.Add(add);

        Children.Add(Heading(T("WpRemembered"), 18));
        Children.Add(Secondary(T("WpRememberedHelp"), new Thickness(0, -4, 0, 8)));
        Children.Add(_remembered);

        _building = false;
        RefreshDisplays();
        RefreshList();
        RefreshPlaylists();
        RefreshRemembered();
    }

    private TextBlock Heading(string text, double size = 0)
    {
        var block = new TextBlock { Text = text };
        block.SetResourceReference(StyleProperty, "SettingsHeading");
        if (size > 0) block.Margin = new Thickness(0, 6, 0, 8);
        return block;
    }

    private static TextBlock Secondary(string text, Thickness margin) =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin }.Themed(TextBlock.ForegroundProperty, "TextSecondary");

    private static TextBlock Label(string text) =>
        new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

    private void Say(string text, bool error = false)
    {
        _status.Text = text;
        _status.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerText" : "TextSecondary");
    }

    // ---- displays

    private void RefreshDisplays()
    {
        var keep = (_displayBox.SelectedItem as DisplayItem)?.Key;
        var connected = DisplayIdentity.Connected();
        _displays = connected.Select((d, i) => new DisplayItem(d.Key,
            $"{i + 1} · {d.Name}{(d.Primary ? " (" + T("WpMainDisplay") + ")" : "")} · {d.Bounds.Width} × {d.Bounds.Height}", d.Name, d.Primary))
            .Where(d => d.Key is not null || d.Primary).ToList();
        _displayBox.SelectionChanged -= DisplayChosen;
        _displayBox.ItemsSource = _displays;
        _displayBox.DisplayMemberPath = nameof(DisplayItem.Label);
        _displayBox.SelectedItem = _displays.FirstOrDefault(d => d.Key == keep && keep is not null) ?? _displays.FirstOrDefault(d => d.Primary) ?? _displays.FirstOrDefault();
        AutomationProperties.SetName(_displayBox, T("WpApplyTo"));
        AutomationProperties.SetName(_fitBox, T("WpFitLabel"));
        _displayBox.SelectionChanged += DisplayChosen;
        SyncFitToDisplay();
        _restore.IsEnabled = Library.CanRestorePrevious(_saved().LiveWallpaperPath);
    }

    private void DisplayChosen(object? sender, SelectionChangedEventArgs e) => SyncFitToDisplay();

    /// <summary>Choosing a display shows the fit it already has.</summary>
    private void SyncFitToDisplay()
    {
        if (_displayBox.SelectedItem is DisplayItem { Key: not null } item && Library.ChoiceFor(item.Key) is { } choice)
            _fitBox.SelectedIndex = (int)choice.Fit;
    }

    private static string FitName(WallpaperFit fit) => T(fit switch { WallpaperFit.Fit => "WpFitOption", WallpaperFit.Span => "WpSpan", _ => "WpFill" });

    // ---- the list of videos

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!_building) RefreshList();
    }

    private IEnumerable<LibraryVideo> Shown() => _filter switch
    {
        1 => Library.Search(_search.Text, favoritesOnly: true),
        2 => Library.Recent().Where(v => string.IsNullOrWhiteSpace(_search.Text) || v.Name.Contains(_search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)),
        _ => Library.Search(_search.Text)
    };

    private void RefreshList()
    {
        _list.Children.Clear();
        var videos = Shown().ToList();
        if (videos.Count == 0)
        {
            _list.Children.Add(Secondary(T("WpEmpty"), new Thickness(0, 4, 0, 8)));
            return;
        }
        foreach (var video in videos) _list.Children.Add(Card(video));
        _restore.IsEnabled = Library.CanRestorePrevious(_saved().LiveWallpaperPath);
    }

    private Border Card(LibraryVideo video)
    {
        var exists = File.Exists(video.Path);
        var row = new Border();
        row.SetResourceReference(StyleProperty, "SettingsRow");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var picture = new Border { Width = 96, Height = 54, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 12, 0), Background = Brushes.Black, ClipToBounds = true };
        var image = new Image { Stretch = Stretch.UniformToFill };
        picture.Child = new Grid { Children = { new TextBlock { Text = "▶", Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, image } };
        _ = LoadThumbnail(image, video, exists);
        grid.Children.Add(picture);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(info, 1);
        info.Children.Add(new TextBlock { Text = video.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = video.Path });
        var summary = WallpaperProbe.Summary(WallpaperProbe.Facts(video));
        info.Children.Add(Secondary(summary.Length > 0 ? summary : T("WpNoDetails"), new Thickness(0, 2, 8, 0)));
        var usedOn = Library.Data.Displays.Where(d => d.Value.VideoId == video.Id).Select(d => d.Value.Label).Where(l => l.Length > 0).ToList();
        if (usedOn.Count > 0) info.Children.Add(Secondary(string.Format(T("WpInUse"), string.Join(", ", usedOn)), new Thickness(0, 2, 8, 0)));
        foreach (var (show, text, error) in new[]
        {
            (!exists, T("WpMissing") + ". " + T("WpKeepLast"), true),
            (exists && LiveWallpaper.IsFailed(video.Path), T("WpFailed"), true),
            (exists && LiveWallpaper.IsSlow(video.Path), T("WpSlow"), true)
        })
            if (show) info.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 8, 0) }.Themed(TextBlock.ForegroundProperty, error ? "DangerText" : "TextSecondary"));
        grid.Children.Add(info);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 250 };
        Grid.SetColumn(actions, 2);
        if (exists)
        {
            var use = new Button { Content = T("WpUse"), Margin = new Thickness(4, 2, 0, 2) };
            AutomationProperties.SetName(use, T("WpUse") + " " + video.Name);
            use.Click += (_, _) => Use(video);
            actions.Children.Add(use);
        }
        else
        {
            var locate = new Button { Content = T("WpLocate"), Margin = new Thickness(4, 2, 0, 2) };
            AutomationProperties.SetName(locate, T("WpLocate") + " " + video.Name);
            locate.Click += async (_, _) => await Locate(video);
            actions.Children.Add(locate);
        }
        var star = new Button { Content = video.Favorite ? "★" : "☆", Margin = new Thickness(4, 2, 0, 2), ToolTip = T(video.Favorite ? "WpFavRemove" : "WpFavAdd") };
        AutomationProperties.SetName(star, T(video.Favorite ? "WpFavRemove" : "WpFavAdd") + " " + video.Name);
        star.Click += (_, _) => { Library.SetFavorite(video.Id, !video.Favorite); Persist(); RefreshList(); };
        actions.Children.Add(star);
        var plus = new Button { Content = "+", Margin = new Thickness(4, 2, 0, 2), ToolTip = T("WpPlaylistAdd"), IsEnabled = Library.Data.Playlists.Count > 0 };
        AutomationProperties.SetName(plus, T("WpPlaylistAdd") + " " + video.Name);
        plus.Click += (_, _) => PlaylistMenu(plus, video);
        actions.Children.Add(plus);
        var remove = new Button { Content = "✕", Margin = new Thickness(4, 2, 0, 2), ToolTip = T("WpRemove") + ". " + T("WpRemoveHelp") };
        AutomationProperties.SetName(remove, T("WpRemove") + " " + video.Name);
        AutomationProperties.SetHelpText(remove, T("WpRemoveHelp"));
        remove.Click += (_, _) => RemoveVideo(video);
        actions.Children.Add(remove);
        grid.Children.Add(actions);
        row.Child = grid;
        return row;
    }

    private static async Task LoadThumbnail(Image image, LibraryVideo video, bool exists)
    {
        try
        {
            var file = WallpaperLibrary.ThumbnailPath(WallpaperLibrary.ThumbnailFolder, video.Id);
            if (!File.Exists(file) && exists) file = await WallpaperProbe.ThumbnailAsync(video.Path, video.Id) ?? "";
            if (file.Length == 0 || !File.Exists(file)) return;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(file);
            bitmap.CacheOption = BitmapCacheOption.OnLoad; // the file is not held open
            bitmap.DecodePixelWidth = 192;
            bitmap.EndInit();
            bitmap.Freeze();
            image.Source = bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or InvalidOperationException)
        {
            // A video with no preview picture keeps its play mark.
        }
    }

    // ---- actions on a video

    private DisplayItem? Target => _displayBox.SelectedItem as DisplayItem;
    private WallpaperFit SelectedFit => (WallpaperFit)Math.Max(0, _fitBox.SelectedIndex);

    private void Use(LibraryVideo video)
    {
        if (Target is not { } target) return;
        // A display Windows cannot tell apart from another has no key to remember a choice by: say so instead of reporting success.
        if (target.Key is null && !target.Primary) { Say(T("WpNoDisplayKey"), error: true); return; }
        if (!File.Exists(video.Path)) { Say(T("WpMissing") + ". " + T("WpKeepLast"), error: true); RefreshList(); return; }
        var fit = SelectedFit;
        var mainPath = _saved().LiveWallpaperPath;
        // Nothing counts as chosen unless both the library and the settings were saved; otherwise everything goes back.
        var error = Library.CommitChange(() =>
        {
            if (Library.Data.ActivePlaylistId is not null) Library.ActivatePlaylist(null, DateTime.UtcNow); // a video picked by hand ends the playlist
            Library.NoteMainPath(mainPath);
            if (target.Key is not null) Library.Assign(target.Key, target.Name, video.Id, fit);
            Library.MarkUsed(video.Id, DateTime.UtcNow);
        }, () => Commit(s => s with { LiveWallpaper = true, LiveWallpaperPath = target.Primary ? video.Path : s.LiveWallpaperPath }));
        if (error is null)
        {
            if (LiveWallpaper.ForgetFailure(video.Path)) LiveWallpaper.Refresh();
            Say(string.Format(T("WpInUse"), target.Name) + ": " + video.Name);
        }
        else if (error.Length > 0) Say(UiText.LocalizeError(error), error: true);
        RefreshAll();
    }

    private void RestoreClick(object sender, RoutedEventArgs e)
    {
        var mainPath = _saved().LiveWallpaperPath;
        var changed = false;
        string? path = null;
        if (!Library.CanRestorePrevious(mainPath)) return;
        var error = Library.CommitChange(() => changed = Library.RestorePrevious(mainPath, out path),
            () => Commit(s => s with { LiveWallpaper = true, LiveWallpaperPath = path ?? "" }));
        if (error is { Length: > 0 }) Say(UiText.LocalizeError(error), error: true);
        if (changed || error is not null) RefreshAll();
    }

    private void RemoveVideo(LibraryVideo video)
    {
        var path = video.Path;
        var mainPath = _saved().LiveWallpaperPath;
        // Only the entry and its small preview picture go; the video file itself is never touched.
        var removed = false;
        var error = Library.CommitChange(() =>
        {
            Library.NoteMainPath(mainPath);
            removed = Library.Remove(video.Id);
        }, () => removed ? Commit(s => s with { LiveWallpaperPath = string.Equals(s.LiveWallpaperPath, path, StringComparison.OrdinalIgnoreCase) ? "" : s.LiveWallpaperPath }) : null);
        if (error is null && removed) WallpaperProbe.DeleteThumbnail(video.Id); // the picture goes only once the removal is saved
        else if (error is { Length: > 0 }) Say(UiText.LocalizeError(error), error: true);
        RefreshAll();
    }

    private async Task Locate(LibraryVideo video)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = T("WpLocate") + " " + video.Name, Filter = T("LiveWallpaperFilter") + "|" + WallpaperProbe.DialogFilter };
        if (dialog.ShowDialog(_owner) != true) return;
        var facts = await WallpaperProbe.ReadAsync(dialog.FileName);
        if (facts is null) { Say(string.Format(T("WpImportFail"), Path.GetFileName(dialog.FileName)), error: true); return; }
        var old = video.Path;
        var error = Library.CommitChange(() => Library.Locate(video.Id, dialog.FileName, facts.Value),
            () => Commit(s => s with { LiveWallpaperPath = string.Equals(s.LiveWallpaperPath, old, StringComparison.OrdinalIgnoreCase) ? dialog.FileName : s.LiveWallpaperPath }));
        if (error is null)
        {
            WallpaperProbe.DeleteThumbnail(video.Id);
            if (LiveWallpaper.ForgetFailure(dialog.FileName)) LiveWallpaper.Refresh();
        }
        else if (error.Length > 0) Say(UiText.LocalizeError(error), error: true);
        RefreshAll();
    }

    /// <summary>Saves the library; a failure is shown instead of ignored.</summary>
    private void Persist()
    {
        if (Library.Save() is { } error) Say(UiText.LocalizeError(error), error: true);
    }

    /// <summary>Commits the settings; null when saved, otherwise an empty text (the settings window already showed what went wrong).</summary>
    private string? Commit(Func<DockSettings, DockSettings> change) => _commit(change) ? null : "";

    private void RefreshAll()
    {
        RefreshDisplays();
        RefreshList();
        RefreshPlaylists();
        RefreshRemembered();
    }

    private static Button SiteButton(string site, string label, string url, string glyph)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = glyph, FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets") },
            ToolTip = label, Margin = new Thickness(0, 0, 8, 4)
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { AppLog.Write($"Could not open {site}: {ex.Message}"); }
        };
        return button;
    }

    // ---- import

    private async void PickAndImport()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = T("WpImport"), Multiselect = true, Filter = T("LiveWallpaperFilter") + "|" + WallpaperProbe.DialogFilter
        };
        if (dialog.ShowDialog(_owner) != true) return;
        await Import(dialog.FileNames);
    }

    /// <summary>Reads each file's real details first; a file that cannot be read is never added (so an interrupted import leaves nothing half-done).</summary>
    internal async Task<LibraryVideo?> Import(IEnumerable<string> paths)
    {
        LibraryVideo? last = null;
        foreach (var path in paths)
        {
            if (WallpaperProbe.IsUnplayableVideo(path)) { Say(string.Format(T("WpImportFormat"), Path.GetFileName(path)), error: true); continue; }
            if (!WallpaperProbe.IsVideoFile(path)) { Say(T("WpImportNotVideo"), error: true); continue; }
            Say(T("WpImporting"));
            var facts = await WallpaperProbe.ReadAsync(path);
            if (facts is null) { Say(string.Format(T("WpImportFail"), Path.GetFileName(path)), error: true); continue; }
            LibraryVideo? added = null;
            if (Library.CommitChange(() => added = Library.Add(path, facts.Value, DateTime.UtcNow)) is { } importError)
            {
                Say(UiText.LocalizeError(importError), error: true);
                continue;
            }
            last = added;
            await WallpaperProbe.ThumbnailAsync(path, last!.Id);
            Say(string.Format(T("WpImported"), last.Name));
            RefreshList();
        }
        return last;
    }

    /// <summary>The older "Choose video…" button: imports the file and shows it on the main display.</summary>
    internal async Task ImportAndUseOnMain(string path)
    {
        if (await Import([path]) is not { } video) return;
        if (_displays.FirstOrDefault(d => d.Primary) is { } main) _displayBox.SelectedItem = main;
        _fitBox.SelectedIndex = (int)WallpaperFit.Fill;
        Use(video);
    }

    internal void DragOverPage(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    internal async void DropOnPage(DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        await Import(files.Where(File.Exists));
    }

    // ---- playlists

    private void NewPlaylist()
    {
        Library.AddPlaylist(string.Format(T("WpPlaylistDefault"), Library.Data.Playlists.Count + 1));
        Persist();
        RefreshPlaylists();
        RefreshList();
    }

    private void PlaylistMenu(Button anchor, LibraryVideo video)
    {
        var menu = new ContextMenu { PlacementTarget = anchor };
        foreach (var playlist in Library.Data.Playlists)
        {
            var item = new MenuItem { Header = playlist.Name, IsCheckable = true, IsChecked = playlist.VideoIds.Contains(video.Id) };
            item.Click += (_, _) =>
            {
                if (item.IsChecked) { if (!playlist.VideoIds.Contains(video.Id)) playlist.VideoIds.Add(video.Id); }
                else playlist.VideoIds.Remove(video.Id);
                Persist();
                if (Library.Data.ActivePlaylistId == playlist.Id) _commit(s => s);
                RefreshPlaylists();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void RefreshPlaylists()
    {
        _playlists.Children.Clear();
        if (Library.Data.Playlists.Count == 0) _playlists.Children.Add(Secondary(T("WpPlaylistHint"), new Thickness(0, 0, 0, 4)));
        foreach (var playlist in Library.Data.Playlists) _playlists.Children.Add(PlaylistCard(playlist));
    }

    private Border PlaylistCard(WallpaperPlaylistInfo playlist)
    {
        var active = Library.Data.ActivePlaylistId == playlist.Id;
        var row = new Border();
        row.SetResourceReference(StyleProperty, "SettingsRow");
        var stack = new StackPanel();
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var delete = new Button { Content = T("WpDelete"), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(delete, Dock.Right);
        delete.Click += (_, _) =>
        {
            var wasActive = Library.Data.ActivePlaylistId == playlist.Id;
            Library.RemovePlaylist(playlist.Id);
            Persist();
            if (wasActive) _commit(s => s);
            RefreshPlaylists();
            RefreshList();
        };
        var play = new Button { Content = T(active ? "WpStop" : "WpPlay"), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(play, Dock.Right);
        play.Click += (_, _) =>
        {
            Library.ActivatePlaylist(active ? null : playlist.Id, DateTime.UtcNow);
            Persist();
            _commit(s => s with { LiveWallpaper = true });
            RefreshPlaylists();
        };
        var name = new TextBox { Text = playlist.Name, MinWidth = 160, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(name, T("WpPlaylists"));
        name.LostFocus += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text) || name.Text == playlist.Name) return;
            playlist.Name = name.Text.Trim();
            Persist();
        };
        top.Children.Add(delete);
        top.Children.Add(play);
        top.Children.Add(name);
        stack.Children.Add(top);

        var names = playlist.VideoIds.Select(id => Library.Video(id)?.Name).OfType<string>().ToList();
        stack.Children.Add(Secondary(string.Format(T("WpPlaylistCount"), names.Count) + (active ? " · " + T("WpPlaying") : "")
            + (names.Count > 0 ? " · " + string.Join(", ", names) : ""), new Thickness(0, 0, 0, 6)));
        if (names.Count < 2) stack.Children.Add(Secondary(T("WpPlaylistOne"), new Thickness(0, 0, 0, 6)));

        var options = new WrapPanel();
        options.Children.Add(Label(T("WpEvery")));
        // A stored interval that is not in the fixed list (a hand-edited file) is listed as it is, so the page shows what really runs.
        var intervals = WallpaperPlaylist.IntervalChoices(IntervalMinutes, playlist.IntervalMinutes);
        var every = new ComboBox { MinWidth = 90, Margin = new Thickness(0, 0, 12, 4), ItemsSource = intervals.Select(m => m >= 60 && m % 60 == 0 ? string.Format(T("WpHours"), m / 60) : string.Format(T("WpMinutes"), m)).ToList() };
        every.SelectedIndex = Array.IndexOf(intervals, playlist.IntervalMinutes);
        AutomationProperties.SetName(every, T("WpEvery"));
        every.SelectionChanged += (_, _) =>
        {
            if (every.SelectedIndex < 0 || playlist.IntervalMinutes == intervals[every.SelectedIndex]) return;
            playlist.IntervalMinutes = intervals[every.SelectedIndex];
            Persist();
        };
        options.Children.Add(every);
        var shuffle = new CheckBox { Content = T("WpShuffle"), IsChecked = playlist.Shuffle, Margin = new Thickness(0, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
        shuffle.Click += (_, _) => { playlist.Shuffle = shuffle.IsChecked == true; Persist(); if (active) _commit(s => s); };
        options.Children.Add(shuffle);
        options.Children.Add(Label(T("WpLayout")));
        var layout = new ComboBox { MinWidth = 200, Margin = new Thickness(0, 0, 0, 4), ItemsSource = new[] { T("WpLayoutSame"), T("WpLayoutDifferent"), T("WpLayoutSpan") }, SelectedIndex = (int)playlist.Layout };
        AutomationProperties.SetName(layout, T("WpLayout"));
        layout.SelectionChanged += (_, _) =>
        {
            if (layout.SelectedIndex < 0 || (int)playlist.Layout == layout.SelectedIndex) return;
            playlist.Layout = (PlaylistLayout)layout.SelectedIndex;
            Persist();
            if (active) _commit(s => s);
        };
        options.Children.Add(layout);
        stack.Children.Add(options);
        row.Child = stack;
        return row;
    }

    // ---- remembered displays

    private void RefreshRemembered()
    {
        _remembered.Children.Clear();
        var connected = _displays.Select(d => d.Key).ToHashSet();
        var missing = Library.Data.Displays.Where(d => !connected.Contains(d.Key)).ToList();
        if (missing.Count == 0) { _remembered.Visibility = Visibility.Collapsed; return; }
        _remembered.Visibility = Visibility.Visible;
        foreach (var (key, choice) in missing)
        {
            var row = new Border();
            row.SetResourceReference(StyleProperty, "SettingsRow");
            var dock = new DockPanel();
            var forget = new Button { Content = T("WpForget"), Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(forget, Dock.Right);
            AutomationProperties.SetName(forget, T("WpForget") + " " + choice.Label);
            forget.Click += (_, _) => { Library.Unassign(key); Persist(); RefreshRemembered(); RefreshDisplays(); };
            dock.Children.Add(forget);
            dock.Children.Add(new TextBlock
            {
                Text = $"{(choice.Label.Length > 0 ? choice.Label : key)} · {Library.Video(choice.VideoId)?.Name} · {FitName(choice.Fit)} · {T("WpNotConnected")}",
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
            });
            row.Child = dock;
            _remembered.Children.Add(row);
        }
    }
}

internal static class WallpaperPanelExtensions
{
    /// <summary>Gives a control a theme brush by resource name (it follows the theme when it changes).</summary>
    internal static T Themed<T>(this T element, DependencyProperty property, string resource) where T : FrameworkElement
    {
        element.SetResourceReference(property, resource);
        return element;
    }
}
