using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Dock groups ("sub-docks"): one dock icon that holds a named set of apps and opens them as a small grid.</summary>
public partial class MainWindow
{
    private readonly Dictionary<string, Widgets.AppGroupCard> _groupCards = new(StringComparer.Ordinal);

    /// <summary>The group's icon: up to four of its apps' icons on one tile.</summary>
    private BitmapSource GroupIconFor(string id) =>
        TileOf([.. (Groups.Find(_preferences.Current.AppGroups, id)?.Members ?? []).Take(4).Select(app => (ImageSource?)ShortcutIcon(app.Target))]);

    private static BitmapSource TileOf(IReadOnlyList<ImageSource?> members)
    {
        var tile = Widgets.GroupIcon.Render(members);
        if (members.Any(Services.ShellHelper.IsStandIn)) Services.ShellHelper.MarkStandIn(tile);
        return tile;
    }

    private void ToggleGroupCard(DockApp app, FrameworkElement anchor)
    {
        var id = Groups.IdOf(app.ExecutablePath);
        if (id is null) return;
        if (_groupCards.TryGetValue(id, out var known) && !ReferenceEquals(known.Anchor, anchor)) { known.Close(); _groupCards.Remove(id); }
        if (!_groupCards.TryGetValue(id, out var card))
        {
            card = new Widgets.AppGroupCard(anchor, () => Groups.Find(_preferences.Current.AppGroups, id), SaveGroup,
                member => OpenDockApp(new DockApp(member.Name, member.Target) { IsCustomShortcut = !InstalledApp.IsShellTarget(member.Target) && !member.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) }),
                path => Describe(path).Target is { } target && Groups.Acceptable(target) ? target : null,
                target => ShortcutIcon(target));
            _groupCards[id] = card;
        }
        card.Toggle();
    }

    /// <summary>Saves a changed group and brings its dock icon (picture and name) up to date.</summary>
    private void SaveGroup(AppGroup group)
    {
        SavePreferences(_preferences.Current with { AppGroups = Groups.With(_preferences.Current.AppGroups, group) });
        var target = Groups.TargetFor(group.Id);
        if (_pinnedApps.FirstOrDefault(a => string.Equals(a.ExecutablePath, target, StringComparison.Ordinal)) is not { } item) return;
        if (item.Name != group.Name)
        {
            var index = _pinnedApps.IndexOf(item);
            _pinnedApps[index] = new DockApp(group.Name, target) { IsCustomShortcut = true, Icon = DockIcon(target, true) };
            SaveShortcuts();
        }
        else item.Icon = DockIcon(target, true);
    }

    private void NewAppGroup_Click()
    {
        if ((_preferences.Current.AppGroups?.Count ?? 0) >= Groups.MaxGroups) { Widgets.Ui.ShowHud("IconPlus", UiText.Get("GroupTooMany")); return; }
        var group = new AppGroup(Groups.NewId(), UiText.Get("GroupDefaultName"), []);
        var target = Groups.TargetFor(group.Id);
        SavePreferences(_preferences.Current with { AppGroups = Groups.With(_preferences.Current.AppGroups, group) });
        _pinnedApps.Add(new DockApp(group.Name, target) { IsCustomShortcut = true, Icon = DockIcon(target, true) });
        SaveShortcuts();
        UpdateRunningAppsDivider();
        ResizeDockToContent();
        _replacementSession?.RefreshPosition();
        Widgets.Ui.ShowHud("IconPin", UiText.Get("GroupAdded"));
    }

    /// <summary>"Add to group" for a pinned app: one entry per group.</summary>
    private void AddToGroupMenu(ContextMenu menu, DockApp app)
    {
        foreach (var old in menu.Items.OfType<MenuItem>().Where(item => Equals(item.Tag, "DockhavenAddToGroup")).ToArray()) menu.Items.Remove(old);
        if (Groups.IsGroupTarget(app.ExecutablePath) || _preferences.Current.AppGroups is not { Count: > 0 } groups || !Groups.Acceptable(app.ExecutablePath)) return;
        var parent = Item(UiText.Get("GroupAddTo"), "IconPlus");
        parent.Tag = "DockhavenAddToGroup";
        foreach (var group in groups)
        {
            var item = Item(group.Name, null, group.Members.Any(m => string.Equals(m.Target, app.ExecutablePath, StringComparison.OrdinalIgnoreCase)));
            item.Click += (_, _) =>
            {
                var latest = Groups.Find(_preferences.Current.AppGroups, group.Id);
                if (latest is null) return;
                if (Groups.Add(latest, app.Name, app.ExecutablePath) is { } next) SaveGroup(next);
                else Widgets.Ui.ShowHud("IconPlus", UiText.Get(latest.Members.Count >= Groups.MaxApps ? "GroupFull" : "GroupNothingAdded"));
            };
            parent.Items.Add(item);
        }
        menu.Items.Add(parent);
    }

    private void DisposeGroups()
    {
        foreach (var card in _groupCards.Values) card.Close();
        _groupCards.Clear();
    }
}
