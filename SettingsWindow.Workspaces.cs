using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>The saved workspaces: rename, open and delete. Changes are saved at once, like the wallpaper per desktop.</summary>
public partial class SettingsWindow
{
    private void ShowWorkspaces(DockSettings settings)
    {
        WorkspaceList.Children.Clear();
        var all = settings.Workspaces ?? [];
        if (all.Count == 0)
        {
            WorkspaceList.Children.Add(new TextBlock { Text = UiText.Get("WorkspacesNone"), TextWrapping = TextWrapping.Wrap, Opacity = .7 });
            return;
        }
        foreach (var workspace in all)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var delete = new Button { Content = UiText.Get("WorkspaceDelete"), Margin = new Thickness(6, 0, 0, 0) };
            var open = new Button { Content = UiText.Get("WorkspaceOpen"), Margin = new Thickness(6, 0, 0, 0) };
            var name = new TextBox { Text = workspace.Name, MaxLength = 40 };
            foreach (var button in new[] { delete, open }) { button.SetResourceReference(StyleProperty, "SettingsButton"); DockPanel.SetDock(button, Dock.Right); }
            AutomationProperties.SetName(delete, UiText.Format("WorkspaceDeleteNamed", workspace.Name));
            AutomationProperties.SetName(open, UiText.Format("WorkspaceOpenNamed", workspace.Name));
            AutomationProperties.SetName(name, UiText.Get("WorkspaceRename"));
            name.LostFocus += (_, _) => Rename(workspace.Id, name.Text);
            name.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Rename(workspace.Id, name.Text); };
            open.Click += (_, _) => (Application.Current as App)?.RunWorkspace(workspace.Id, openAgain: false);
            delete.Click += (_, _) => SaveWorkspaces(Workspaces.Without(_preferences.Current.Workspaces, workspace.Id));
            row.Children.Add(delete);
            row.Children.Add(open);
            row.Children.Add(name);
            WorkspaceList.Children.Add(row);
        }
    }

    private void Rename(string id, string typed)
    {
        var all = _preferences.Current.Workspaces;
        if (Workspaces.Find(all, id) is not { } workspace) return;
        var renamed = Workspaces.Rename(workspace, typed);
        if (renamed.Name != workspace.Name) SaveWorkspaces(Workspaces.With(all, renamed));
    }

    private void SaveWorkspaces(IReadOnlyList<Workspace>? next)
    {
        if (_preferences.Save(_preferences.Current with { Workspaces = next }) is { } error) { ShowResult(UiText.LocalizeError(error), error: true); return; }
        _applied = _applied with { Workspaces = _preferences.Current.Workspaces };
        ShowWorkspaces(_preferences.Current);
        UpdateApplyState();
    }
}
