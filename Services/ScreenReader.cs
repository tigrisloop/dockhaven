using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Dockhaven.Services;

/// <summary>
/// Screen-reader names and keyboard use for the controls that dock widgets, the Start menu and the edge panel build in code.
/// Nothing is drawn or moved: a control without a name gets one from its tooltip, its own text or the text of the tile it sits in
/// (all already translated), and a clickable tile (a hand cursor, no button) becomes reachable with Tab and answers Enter and Space.
/// </summary>
internal static class ScreenReader
{
    private static readonly DependencyProperty Prepared = DependencyProperty.RegisterAttached("Prepared", typeof(bool), typeof(ScreenReader));

    /// <summary>Names the tile now (if it is on screen) and again whenever it is loaded, which also covers content added later.</summary>
    internal static void Watch(FrameworkElement view, Func<string> name)
    {
        void Run() => Apply(view, name());
        if (view.IsLoaded) Run();
        view.Loaded += (_, _) => Run();
    }

    /// <summary>Names and keyboard-enables every interactive control under <paramref name="root"/>. <paramref name="context"/> is the last-resort name.</summary>
    internal static void Apply(DependencyObject root, string context)
    {
        if (root is FrameworkElement top && string.IsNullOrWhiteSpace(AutomationProperties.GetName(top)) && top is not Control)
            AutomationProperties.SetName(top, context);
        foreach (var node in Walk(root))
        {
            if (node is not FrameworkElement element || (bool)element.GetValue(Prepared)) continue;
            var kind = Classify(element);
            if (kind == Kind.None) continue;
            if (InsideControl(element, root)) continue;
            element.SetValue(Prepared, true);
            if (string.IsNullOrWhiteSpace(AutomationProperties.GetName(element)) && string.IsNullOrWhiteSpace(PeerName(element)))
                AutomationProperties.SetName(element, NameFor(element) ?? context);
            if (kind == Kind.Tile && IsPlainClick(element)) MakeKeyboardTile(element);
        }
    }

    internal enum Kind { None, Control, Tile }

    /// <summary>A real control, a clickable tile (hand cursor on something that is not a control), or neither.</summary>
    internal static Kind Classify(FrameworkElement element)
    {
        if (element is ButtonBase or Slider or ComboBox or TextBoxBase or PasswordBox or ListBoxItem or ComboBoxItem or MenuItem or Selector)
            return Kind.Control;
        if (element is Control) return Kind.None;
        if (element.ReadLocalValue(FrameworkElement.CursorProperty) is Cursor cursor && ReferenceEquals(cursor, Cursors.Hand) && element.IsHitTestVisible)
            return Kind.Tile;
        return Kind.None;
    }

    /// <summary>The name Windows would read for a control from its own content (a button's text, a text box's header).</summary>
    internal static string PeerName(FrameworkElement element)
    {
        try { return UIElementAutomationPeer.CreatePeerForElement(element)?.GetName() ?? ""; }
        catch (InvalidOperationException) { return ""; }
    }

    private static string? NameFor(FrameworkElement element)
    {
        var tip = element.ToolTip switch { string label => label, TextBlock block => block.Text, ToolTip { Content: string inner } => inner, _ => null };
        if (!string.IsNullOrWhiteSpace(tip)) return tip.Trim();
        var text = element is ContentControl { Content: DependencyObject content } ? FirstText(content) : FirstText(element);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static string? FirstText(DependencyObject root) =>
        Walk(root).OfType<TextBlock>().Select(t => t.Text).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));

    private static bool InsideControl(FrameworkElement element, DependencyObject root)
    {
        // A tile inside a button or another named tile is part of it, not a second control.
        for (var parent = Parent(element); parent is not null && !ReferenceEquals(parent, root); parent = Parent(parent))
            if (parent is ButtonBase or ListBoxItem or MenuItem) return true;
            else if (parent is FrameworkElement p && Classify(p) == Kind.Tile) return true;
        return false;
    }

    private static DependencyObject? Parent(DependencyObject node) =>
        node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);

    /// <summary>True when the tile answers a click (a mouse-up handler) and not dragging (no mouse-move handler): a slider or a drag handle is not run by Enter.</summary>
    internal static bool IsPlainClick(UIElement element)
    {
        try
        {
            var store = typeof(UIElement).GetProperty("EventHandlersStore", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(element);
            var method = store?.GetType().GetMethod("GetRoutedEventHandlers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            int Count(RoutedEvent routed) => (method?.Invoke(store, [routed]) as RoutedEventHandlerInfo[])?.Length ?? 0;
            return store is not null && Count(UIElement.MouseLeftButtonUpEvent) > 0 && Count(UIElement.MouseMoveEvent) == 0 && Count(UIElement.MouseLeftButtonDownEvent) == 0;
        }
        catch (Exception ex) when (ex is TargetInvocationException or InvalidOperationException or AmbiguousMatchException or MethodAccessException)
        {
            return false; // unknown: the tile keeps its name but is not run by the keyboard
        }
    }

    private static void MakeKeyboardTile(FrameworkElement tile)
    {
        tile.Focusable = true;
        KeyboardNavigation.SetIsTabStop(tile, true);
        tile.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space) || e.OriginalSource != tile) return;
            e.Handled = true;
            Activate(tile);
        };
    }

    /// <summary>
    /// A clickable tile that is reachable with Tab, has a screen-reader name (re-read through <paramref name="name"/> each time it
    /// is asked) and runs <paramref name="action"/> on Enter or Space, the same action its click runs.
    /// </summary>
    internal static void Press(FrameworkElement tile, Func<string> name, Action action)
    {
        AutomationProperties.SetName(tile, name());
        tile.SetValue(Prepared, true);
        tile.Focusable = true;
        KeyboardNavigation.SetIsTabStop(tile, true);
        tile.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space) || e.OriginalSource != tile) return;
            e.Handled = true;
            action();
        };
    }

    /// <summary>
    /// Makes a text block a live region and says <paramref name="text"/> through it (the app grid reads the icon the arrow keys reach).
    /// It interrupts what is being read; <paramref name="polite"/> waits for it, for news the person did not ask for.
    /// </summary>
    internal static void Announce(TextBlock live, string text, bool polite = false)
    {
        if (live.Text == text) return;
        live.Text = text;
        AutomationProperties.SetLiveSetting(live, polite ? AutomationLiveSetting.Polite : AutomationLiveSetting.Assertive);
        UIElementAutomationPeer.CreatePeerForElement(live)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>What a mouse click does: the tile's own press and release handlers run.</summary>
    internal static void Activate(UIElement tile)
    {
        var device = Mouse.PrimaryDevice;
        var time = Environment.TickCount;
        tile.RaiseEvent(new MouseButtonEventArgs(device, time, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent, Source = tile });
        tile.RaiseEvent(new MouseButtonEventArgs(device, time, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent, Source = tile });
        tile.RaiseEvent(new MouseButtonEventArgs(device, time, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent, Source = tile });
        tile.RaiseEvent(new MouseButtonEventArgs(device, time, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent, Source = tile });
    }

    /// <summary>Every element under the root in the logical tree and, once drawn, the visual tree.</summary>
    internal static IEnumerable<DependencyObject> Walk(DependencyObject root)
    {
        var seen = new HashSet<DependencyObject>();
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (!seen.Add(node)) continue;
            yield return node;
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) queue.Enqueue(child);
            if (node is Visual or System.Windows.Media.Media3D.Visual3D)
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
    }
}
