using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>Workspaces: save the open windows with their places, open the set again with one click from the dock, Start or Quick Search.</summary>
public partial class MainWindow
{
    private BitmapSource WorkspaceIconFor(string id) =>
        Widgets.GroupIcon.Render([.. (Workspaces.Find(_preferences.Current.Workspaces, id)?.Members ?? []).Select(w => w.Target).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4).Select(target => (System.Windows.Media.ImageSource?)ShortcutIcon(target))]);

    /// <summary>The windows open now (not minimized, not Dockhaven's own) become a new workspace.</summary>
    private void SaveWorkspace_Click()
    {
        var current = _preferences.Current;
        if ((current.Workspaces?.Count ?? 0) >= Workspaces.MaxWorkspaces) { Widgets.Ui.ShowHud("IconPlus", UiText.Get("WorkspaceTooMany")); return; }
        var displays = Displays.Read();
        var self = Environment.ProcessPath;
        var open = new List<Workspaces.OpenWindow>();
        foreach (var window in _windowTracker?.Snapshot ?? [])
        {
            if (NativeWindowTracker.IsMinimized(window.Handle) || window.DockTarget is not { } target
                || string.Equals(window.ExecutablePath, self, StringComparison.OrdinalIgnoreCase)) continue;
            var display = displays.FirstOrDefault(d => d.Handle == Displays.MonitorFromWindow(window.Handle, 2));
            var bounds = Displays.Bounds(window.Handle);
            if (display.Handle == 0 || bounds.IsEmpty) continue;
            open.Add(new Workspaces.OpenWindow(target, display.Key, display.Work, bounds, WindowPlacement.IsZoomed(window.Handle)));
        }
        var windows = Workspaces.Capture(open);
        if (windows.Count == 0) { Widgets.Ui.ShowHud("IconApps", UiText.Get("WorkspaceNothing")); return; }
        var workspace = new Workspace(Workspaces.NewId(), Workspaces.NextName(current.Workspaces, UiText.Get("WorkspaceDefaultName")), windows);
        SavePreferences(current with { Workspaces = Workspaces.With(current.Workspaces, workspace) });
        Widgets.Ui.ShowHud("IconApps", UiText.Format("WorkspaceSaved", workspace.Name, windows.Count));
    }

    internal void RunWorkspace(string id, bool openAgain) => ((App)Application.Current).RunWorkspace(id, openAgain);

    private void PinWorkspace(Workspace workspace)
    {
        var target = Workspaces.TargetFor(workspace.Id);
        if (_pinnedApps.Any(a => string.Equals(a.ExecutablePath, target, StringComparison.Ordinal))) return;
        _pinnedApps.Add(new DockApp(workspace.Name, target) { IsCustomShortcut = true, Icon = DockIcon(target, true) });
        SaveShortcuts();
        UpdateRunningAppsDivider();
        ResizeDockToContent();
    }

    /// <summary>A workspace renamed or deleted in Settings: its dock item follows (new name and picture, or removed).</summary>
    private void RefreshWorkspaceItems()
    {
        var changed = false;
        foreach (var item in _pinnedApps.Where(a => Workspaces.IsWorkspaceTarget(a.ExecutablePath)).ToArray())
        {
            var index = _pinnedApps.IndexOf(item);
            if (Workspaces.Find(_preferences.Current.Workspaces, Workspaces.IdOf(item.ExecutablePath)) is not { } workspace) { _pinnedApps.RemoveAt(index); changed = true; }
            else
            {
                var icon = DockIcon(item.ExecutablePath, true);
                if (item.Name != workspace.Name) { _pinnedApps[index] = new DockApp(workspace.Name, item.ExecutablePath) { IsCustomShortcut = true, Icon = icon }; changed = true; }
                else item.Icon = icon;
            }
        }
        if (changed) { SaveShortcuts(); UpdateRunningAppsDivider(); ResizeDockToContent(); }
    }

    private void AddWorkspaceMenu(ContextMenu menu)
    {
        var parent = Item(UiText.Get("Workspaces"), "IconApps");
        var save = Item(UiText.Get("WorkspaceSave"), "IconPlus");
        save.Click += (_, _) => SaveWorkspace_Click();
        parent.Items.Add(save);
        var all = _preferences.Current.Workspaces ?? [];
        if (all.Count > 0) parent.Items.Add(new Separator());
        foreach (var workspace in all)
        {
            var item = Item(workspace.Name, "IconApps");
            var open = Item(UiText.Get("WorkspaceOpen"), "IconArrowRight");
            open.Click += (_, _) => RunWorkspace(workspace.Id, openAgain: false);
            item.Items.Add(open);
            var again = Item(UiText.Get("WorkspaceOpenAgain"), "IconArrowRight");
            again.Click += (_, _) => RunWorkspace(workspace.Id, openAgain: true);
            item.Items.Add(again);
            var pin = Item(UiText.Get("WorkspacePin"), "IconPin");
            pin.Click += (_, _) => PinWorkspace(workspace);
            pin.IsEnabled = !_pinnedApps.Any(a => a.ExecutablePath == Workspaces.TargetFor(workspace.Id));
            item.Items.Add(pin);
            var delete = Item(UiText.Get("WorkspaceDelete"), "IconClose");
            delete.Click += (_, _) => SavePreferences(_preferences.Current with { Workspaces = Workspaces.Without(_preferences.Current.Workspaces, workspace.Id) });
            item.Items.Add(delete);
            parent.Items.Add(item);
        }
        menu.Items.Add(parent);
    }
}
