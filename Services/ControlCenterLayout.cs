namespace Dockhaven.Services;

/// <summary>Which Control Center cards the user hid, and the order they put the rest in. Saved in settings (and so in backups).</summary>
public sealed record ControlCenterLayout(IReadOnlyList<string>? Order = null, IReadOnlyList<string>? Hidden = null)
{
    /// <summary>The cards below the fixed top tiles, in the order they show by default.</summary>
    public static readonly IReadOnlyList<string> Known = ["volume", "brightness", "battery", "keepawake", "shortcuts"];

    /// <summary>Shortcuts is the way back to settings and to the layout editor: it can move but cannot be hidden.</summary>
    internal const string Pinned = "shortcuts";

    /// <summary>
    /// Where a top tile goes in the two columns: left, right, next row. With an odd number the first one (the network) takes a whole row,
    /// so no tile is left alone beside a hole.
    /// </summary>
    internal static (int Row, int Column, bool Wide) Cell(int index, int count)
    {
        var wide = count % 2;
        if (index < wide) return (0, 0, true);
        return ((index + wide) / 2, (index + wide) % 2, false);
    }

    /// <summary>Only known cards, each once; an unknown or repeated name from a hand-edited file is dropped.</summary>
    internal static ControlCenterLayout? Clean(ControlCenterLayout? layout)
    {
        if (layout is null) return null;
        var order = (layout.Order ?? []).Where(Known.Contains).Distinct().ToArray();
        var hidden = (layout.Hidden ?? []).Where(key => Known.Contains(key) && key != Pinned).Distinct().ToArray();
        return order.Length == 0 && hidden.Length == 0 ? null : new ControlCenterLayout(order, hidden);
    }

    /// <summary>
    /// The cards to show now and the ones hidden. <paramref name="present"/> are the cards that exist on this PC at this moment
    /// (no battery card on a desktop PC); a card the saved order does not mention (a newer one) goes where its default place is.
    /// </summary>
    internal static (IReadOnlyList<string> Shown, IReadOnlyList<string> Hidden) Arrange(ControlCenterLayout? layout, IReadOnlyCollection<string> present)
    {
        var clean = Clean(layout);
        var order = new List<string>(clean?.Order ?? []);
        foreach (var key in Known)
        {
            if (order.Contains(key)) continue;
            // Not saved yet: after the card that comes before it by default, so a new card is not thrown to the end.
            var before = Known.TakeWhile(other => other != key).LastOrDefault(order.Contains);
            order.Insert(before is null ? 0 : order.IndexOf(before) + 1, key);
        }
        var hidden = clean?.Hidden ?? [];
        return ([.. order.Where(key => present.Contains(key) && !hidden.Contains(key))], [.. order.Where(key => present.Contains(key) && hidden.Contains(key))]);
    }

    /// <summary>The layout with a card moved one place up (-1) or down (+1) among the cards shown.</summary>
    internal static ControlCenterLayout Move(ControlCenterLayout? layout, IReadOnlyCollection<string> present, string key, int delta)
    {
        var (shown, hidden) = Arrange(layout, present);
        var list = shown.ToList();
        var at = list.IndexOf(key);
        var to = at + Math.Sign(delta);
        if (at < 0 || to < 0 || to >= list.Count) return layout ?? new ControlCenterLayout(list, hidden);
        (list[at], list[to]) = (list[to], list[at]);
        return new ControlCenterLayout([.. list, .. hidden], hidden);
    }

    /// <summary>The layout with a card hidden (or shown again).</summary>
    internal static ControlCenterLayout SetHidden(ControlCenterLayout? layout, IReadOnlyCollection<string> present, string key, bool hide)
    {
        if (key == Pinned && hide) return layout ?? new ControlCenterLayout();
        var (shown, hiddenNow) = Arrange(layout, present);
        var visible = shown.Where(other => other != key).ToList();
        var hidden = hiddenNow.Where(other => other != key).ToList();
        // Shown again: at the end of the visible cards; the user can move it from there.
        if (hide) hidden.Add(key); else visible.Add(key);
        // Cards this PC does not have stay remembered (a backup moves between PCs).
        var elsewhere = (Clean(layout)?.Hidden ?? []).Where(other => !present.Contains(other));
        return new ControlCenterLayout([.. visible, .. hidden], [.. hidden, .. elsewhere]);
    }
}
