using System.Windows.Controls;

namespace Dockhaven.Services;

/// <summary>
/// The "Picture in picture" items of the dock's menus and of the pictures' own menu. A window that lets clicks through cannot be
/// reached with the mouse, so every dock menu lists all pinned windows, also those of other programs.
/// </summary>
internal static class PipMenu
{
    private const string MenuTag = "DockhavenPip";
    private static readonly int[] Alphas = [100, 80, 60, 40];

    /// <summary>Adds the item for <paramref name="target"/> (0: the menu has no window) and for what is pinned already.</summary>
    internal static void Add(ContextMenu menu, nint target, PipHost host, Action<nint> chooseArea)
    {
        foreach (var old in menu.Items.OfType<MenuItem>().Where(item => Equals(item.Tag, MenuTag)).ToArray()) menu.Items.Remove(old);
        var own = target == 0 ? null : host.Find(target);
        if (target == 0 && host.Items.Count == 0) return;
        var root = new MenuItem { Tag = MenuTag, Header = UiText.Get("Pip_Menu") };
        if (target != 0 && own is null)
        {
            root.Items.Add(Item("Pip_Whole", () => host.Open(target)));
            root.Items.Add(Item("Pip_Area", () => chooseArea(target)));
            if (host.Items.Count > 0) root.Items.Add(new Separator());
        }
        if (host.Items.Count == 1 && (target == 0 || own is not null)) Options(root.Items, host.Items[0], host, chooseArea);
        else
            foreach (var view in host.Items.OrderByDescending(view => ReferenceEquals(view, own)))
            {
                var one = new MenuItem { Header = view.Title.Replace("_", "__") }; // an underscore would mark an access key
                Options(one.Items, view, host, chooseArea);
                root.Items.Add(one);
            }
        menu.Items.Add(root);
    }

    /// <summary>What can be done with one pinned window.</summary>
    internal static void Options(ItemCollection items, IPipView view, PipHost host, Action<nint> chooseArea)
    {
        var through = Check("Pip_ClickThrough", view.ClickThrough);
        through.Click += (_, _) => host.SetClickThrough(view, through.IsChecked);
        items.Add(through);

        var opacity = new MenuItem { Header = UiText.Get("Pip_Opacity") };
        foreach (var percent in Alphas)
        {
            var one = new MenuItem { Header = UiText.Format("Pip_Percent", percent), IsCheckable = true, IsChecked = view.Alpha == percent };
            one.Click += (_, _) => view.Alpha = percent;
            opacity.Items.Add(one);
        }
        items.Add(opacity);

        var corner = new MenuItem { Header = UiText.Get("Pip_Corner") };
        foreach (var to in new[] { PipCorner.TopLeft, PipCorner.TopRight, PipCorner.BottomLeft, PipCorner.BottomRight })
        {
            var one = Check("Pip_" + to, view.Corner == to);
            one.Click += (_, _) => view.MoveTo(to);
            corner.Items.Add(one);
        }
        items.Add(corner);

        items.Add(Item("Pip_Area", () => chooseArea(view.Source)));
        var whole = Item("Pip_Whole", () => view.Area = null);
        whole.IsEnabled = view.Area is not null;
        items.Add(whole);
        items.Add(Item("Pip_Close", () => host.Close(view)));
    }

    private static MenuItem Check(string key, bool on) => new() { Header = UiText.Get(key), IsCheckable = true, IsChecked = on };

    private static MenuItem Item(string key, Action run)
    {
        var item = new MenuItem { Header = UiText.Get(key) };
        item.Click += (_, _) => run();
        return item;
    }
}
