using System.Windows;
using System.Windows.Controls;
using Dockhaven.Services;

namespace Dockhaven;

/// <summary>"Quick actions" on the menu of a pinned picture or video.</summary>
public partial class MainWindow
{
    private const string MediaActionsTag = "MediaActionsItem";

    /// <summary>The same menu serves one tile after another: the entry of the last one goes first.</summary>
    internal static void MediaActionsMenu(ItemsControl menu, string path, bool pinned, Action<string> open)
    {
        foreach (var old in menu.Items.OfType<MenuItem>().Where(item => item.Tag as string == MediaActionsTag).ToList()) menu.Items.Remove(old);
        if (!pinned || !MediaOutput.Offers(path)) return;
        var entry = new MenuItem { Tag = MediaActionsTag, Header = UiText.Get("MediaActions") };
        entry.Click += (_, _) => open(path);
        menu.Items.Add(entry);
    }
}
