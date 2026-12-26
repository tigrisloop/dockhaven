using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Threading;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>One command of the program in front. <paramref name="Run"/> is false when it is no longer there; it never throws.</summary>
internal sealed record AppCommand(string Label, string Path, string Shortcut, Func<bool> Run);

/// <summary>A row of the menu search.</summary>
internal abstract record MenuRow(string Id, string Title) : QuickResult(Id, Title);

internal sealed record MenuResult(nint Window, AppCommand Command, int Index) : MenuRow("menu:" + Index, Shown(Command.Label))
{
    /// <summary>"Open..." stays "Open..." in a right-to-left list: a mark keeps the dots of a left-to-right text at its end.</summary>
    internal static string Shown(string label) =>
        char.IsLetterOrDigit(label[^1]) || label.Any(c => c is >= '\u0590' and <= '\u08FF') ? label : label + "\u200E";

    /// <summary>The menus on the way to the command, and its shortcut text when the program shows one.</summary>
    internal string Detail => string.Join(" \u00B7 ", new[] { Command.Path, Command.Shortcut }.Where(part => part.Length > 0));
}

/// <summary>Why there is no command to pick.</summary>
internal sealed record MenuNote(string Key) : MenuRow("menu-note", UiText.Get(Key));

/// <summary>Finds and runs the menu and ribbon commands of another program's window: its classic menu first, else UI Automation.</summary>
internal static class MenuSearch
{
    private const string Between = " \u203A ";
    private const int MaxElements = 2000, MaxDepth = 12, WalkLimit = 1500, RunLimit = 2000;

    /// <summary>What the program in front offers. Slow: call it off the UI thread.</summary>
    internal static IReadOnlyList<AppCommand> Read(nint window, CancellationToken cancel)
    {
        AppCommand[] menu =
        [
            .. ApplicationWindowMenu.Read(window, cancel).Select(command => new AppCommand(command.Label,
                string.Join(Between, command.Path.SkipLast(1).Select(step => step.Label)), command.Shortcut,
                () => ApplicationWindowMenu.Invoke(command)))
        ];
        return menu.Length > 0 || cancel.IsCancellationRequested ? menu : ReadAutomation(window, cancel);
    }

    /// <summary>Runs a picked command: the window comes to the front first. Says so when that cannot be done.</summary>
    internal static void Run(MenuResult result) =>
        Run(result, NativeWindowTracker.Activate, key => Ui.ShowHud("IconApps", UiText.Get(key)));

    /// <summary>
    /// Everything that touches the other program runs off the calling thread: bringing a window to the front waits for its
    /// program, and one that stopped answering must not hold the dock. <paramref name="report"/> is called on the calling thread.
    /// The right to change the window in front belongs to the process, so another of its threads has it too.
    /// </summary>
    internal static void Run(MenuResult result, Func<nint, bool> activate, Action<string> report)
    {
        var ui = Dispatcher.CurrentDispatcher;
        var window = result.Window;
        Task.Run(() =>
        {
            if (!IsHungAppWindow(window) && IsWindowEnabled(window) && activate(window) && result.Command.Run()) return;
            var why = IsHungAppWindow(window) ? "MenuSearchNotResponding" : "MenuSearchGone";
            ui.BeginInvoke(() => report(why));
        });
    }

    /// <summary>
    /// Menu items and buttons that can be pressed, top levels first. The walk runs on its own thread and is left behind when it
    /// takes too long, so a program that stops answering cannot hold the search.
    /// </summary>
    private static IReadOnlyList<AppCommand> ReadAutomation(nint window, CancellationToken cancel)
    {
        var found = new List<AppCommand>();
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var walk = Task.Run(() => Walk(window, found, stop.Token));
        try { walk.Wait(WalkLimit, cancel); }
        catch (OperationCanceledException) { }
        stop.Cancel();
        lock (found) return [.. found];
    }

    private static void Walk(nint window, List<AppCommand> found, CancellationToken stop)
    {
        try
        {
            var cache = new CacheRequest();
            foreach (var property in new[]
            {
                AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.IsEnabledProperty,
                AutomationElement.AutomationIdProperty, AutomationElement.AcceleratorKeyProperty,
                AutomationElement.IsInvokePatternAvailableProperty, AutomationElement.IsTogglePatternAvailableProperty,
                AutomationElement.IsExpandCollapsePatternAvailableProperty
            }) cache.Add(property);
            var walker = TreeWalker.ControlViewWalker;
            var next = new Queue<(AutomationElement Element, string Path, int Depth)>();
            next.Enqueue((AutomationElement.FromHandle(window), "", 0));
            var seen = 0;
            while (next.TryDequeue(out var parent))
                for (var element = walker.GetFirstChild(parent.Element, cache); element is not null; element = walker.GetNextSibling(element, cache))
                {
                    if (stop.IsCancellationRequested || ++seen > MaxElements) return;
                    var type = element.Cached.ControlType;
                    // The title bar has the window's own buttons; documents, lists and trees hold content, not commands.
                    if (type == ControlType.TitleBar || type == ControlType.Document || type == ControlType.Edit || type == ControlType.List
                        || type == ControlType.Tree || type == ControlType.DataGrid || type == ControlType.Table || type == ControlType.ScrollBar
                        || element.Cached.AutomationId == "SystemMenuBar") continue;
                    var name = element.Cached.Name.Trim();
                    var item = type == ControlType.MenuItem;
                    if (name.Length > 0 && element.Cached.IsEnabled && (item || type == ControlType.Button || type == ControlType.SplitButton)
                        && (Has(element, AutomationElement.IsInvokePatternAvailableProperty) || Has(element, AutomationElement.IsTogglePatternAvailableProperty)
                            || item && Has(element, AutomationElement.IsExpandCollapsePatternAvailableProperty)))
                    {
                        var target = element;
                        lock (found) found.Add(new(name, parent.Path, element.Cached.AcceleratorKey, () => Press(target, name)));
                    }
                    if (parent.Depth >= MaxDepth) continue;
                    var named = name.Length > 0 && (item || type == ControlType.Menu || type == ControlType.ToolBar || type == ControlType.Group
                        || type == ControlType.Tab || type == ControlType.TabItem);
                    next.Enqueue((element, !named ? parent.Path : parent.Path.Length == 0 ? name : parent.Path + Between + name, parent.Depth + 1));
                }
        }
        catch (Exception ex) when (Gone(ex)) { }

        static bool Has(AutomationElement element, AutomationProperty pattern) => element.GetCachedPropertyValue(pattern) is true;
    }

    private static bool Press(AutomationElement element, string name)
    {
        var press = Task.Run(() =>
        {
            try
            {
                if (element.Current.Name.Trim() != name || !element.Current.IsEnabled) return false;
                if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) ((InvokePattern)invoke).Invoke();
                else if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)) ((TogglePattern)toggle).Toggle();
                else if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand)) ((ExpandCollapsePattern)expand).Expand();
                else return false;
                return true;
            }
            catch (Exception ex) when (Gone(ex)) { return false; }
        });
        // No answer in time: the program is taken to be busy with the command, for example behind a dialog it opened.
        return !press.Wait(RunLimit) || press.Result;
    }

    /// <summary>What UI Automation throws when the other program closed, changed or stopped answering.</summary>
    private static bool Gone(Exception ex) =>
        ex is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or ArgumentException or COMException or TimeoutException;

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsHungAppWindow(nint window);
}

/// <summary>
/// The commands of one window, for a ">" search. They are read at the first search and then kept for as long as Quick Search is
/// open. A read is stopped by the next key; a stopped one is not kept.
/// </summary>
internal sealed class MenuSource(nint window, Func<nint, bool>? elevated = null) : IQuickSource
{
    internal const char Prefix = '>';
    private const int MaxShown = 50;
    private readonly object _reading = new();
    private IReadOnlyList<AppCommand>? _commands;

    public IReadOnlyList<QuickResult> Find(string query, CancellationToken cancel)
    {
        if (window == 0 || !IsWindow(window)) return [new MenuNote("MenuSearchNone")];
        // Windows keeps messages and UI Automation away from a program with more rights (UIPI).
        if ((elevated ?? NativeWindowTracker.IsElevated)(window)) return [new MenuNote("MenuSearchElevated")];
        if (MenuSearch.IsHungAppWindow(window)) return [new MenuNote("MenuSearchNotResponding")];
        IReadOnlyList<AppCommand> commands;
        lock (_reading)
        {
            if (_commands is null)
            {
                if (cancel.IsCancellationRequested) return [];
                var read = MenuSearch.Read(window, cancel);
                if (cancel.IsCancellationRequested) return [];
                _commands = read;
            }
            commands = _commands;
        }
        if (commands.Count == 0) return [new MenuNote("MenuSearchNone")];
        var text = query.TrimStart(Prefix).Trim();
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        MenuResult[] found =
        [
            .. commands.Select((command, index) => (Row: new MenuResult(window, command, index), Rank: Rank(command, text, compare)))
                .Where(match => match.Rank != int.MaxValue)
                .OrderBy(match => match.Rank)          // within one rank the order of the menu stays
                .Take(MaxShown)
                .Select(match => match.Row)
        ];
        return found.Length > 0 ? found : [new MenuNote("MenuSearchNoMatch")];
    }

    /// <summary>The name decides; words spread over the menu names and the command ("file save") come after.</summary>
    private static int Rank(AppCommand command, string text, CompareInfo compare)
    {
        if (text.Length == 0) return 0;
        var rank = QuickSearchActions.NameRank(command.Label, text, compare);
        if (rank != int.MaxValue) return rank;
        var whole = command.Path + " " + command.Label;
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => compare.IndexOf(whole, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0) ? 6 : int.MaxValue;
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindow(nint window);
}
