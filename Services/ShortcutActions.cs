using System.Runtime.InteropServices;
using Dockhaven.Models;
using Dockhaven.Widgets;

namespace Dockhaven.Services;

/// <summary>One thing a shortcut can do: its id, its name, its built-in keys and what it runs.</summary>
internal sealed record ShortcutAction(string Id, Func<string> Title, KeyChord? Default, Action<App> Run)
{
    /// <summary>Works on the full dock only (it moves the keyboard or the widgets that only that dock has).</summary>
    internal bool FullDockOnly { get; init; }

    /// <summary>A window command: its keys are not taken while PowerToys FancyZones runs and uses them too.</summary>
    internal bool YieldsToFancyZones { get; init; }

    /// <summary>The switch on this row, where 1.2.0 had one.</summary>
    internal ShortcutSwitch? Switch { get; init; }

    /// <summary>The row of a feature that is switched on elsewhere: it has its keys only while this is true.</summary>
    internal Func<DockSettings, bool>? While { get; init; }

    /// <summary>A key of the Mars box: taken only while the box is open (<see cref="ShortcutHost.OpenBox"/>).</summary>
    internal bool BoxKey { get; init; }
}

/// <summary>
/// A row's switch. <paramref name="Gates"/>: it turns the shortcut itself on and off (the four shortcuts that are off by default).
/// Otherwise it is the switch of what Windows' own keys do (Start, Alt+Tab), and a recorded shortcut works either way.
/// </summary>
internal sealed record ShortcutSwitch(Func<string> Label, Func<DockSettings, bool> Get, Func<DockSettings, bool, DockSettings> Set, bool Gates, string Icon = "IconKeyboard");

/// <summary>What one row's keys are under the given settings, and whether they work.</summary>
internal readonly record struct ShortcutBinding(ShortcutAction Action, KeyChord? Chord, bool Custom, bool On, string? TakenBy)
{
    internal bool Active => On && Chord is not null && TakenBy is null;
}

/// <summary>Every shortcut of Dockhaven, in one table. The settings page, the registration and the mouse buttons all read it.</summary>
internal static class ShortcutActions
{
    private const uint AltShift = KeyChord.Alt | KeyChord.Shift, CtrlAlt = KeyChord.Ctrl | KeyChord.Alt;

    internal static readonly IReadOnlyList<ShortcutAction> All = Build();

    private static List<ShortcutAction> Build()
    {
        static Func<string> Text(string key) => () => UiText.Get(key);
        // (Alt+Space and Ctrl+Alt+Space are usually taken by other apps' quick launchers.)
        List<ShortcutAction> all =
        [
            new("quicksearch", Text("HotAction_quicksearch"), new(AltShift, 0x20 /* Space */), _ => QuickSearchWindow.Toggle()),
            new("overview", Text("HotAction_overview"), new(CtrlAlt, 0x26 /* Up */), app => WindowOverviewWindow.Toggle(Windows(app))),
            new("launcher", Text("HotkeysAppGrid"), new(CtrlAlt, 0x28 /* Down */), _ => AppGridWindow.Toggle()),
            new("notifications", Text("NotificationsTitle"), new(CtrlAlt, 0x25 /* Left */), _ => NotificationCenter.Shared.Toggle()),
            new("controlcenter", Text("ControlCenterTitle"), new(CtrlAlt, 0x27 /* Right */), _ => ControlCenter.Shared.Toggle()),
            new("dockkeys", Text("HotkeysDockKeyboard"), new(AltShift, 'D'), app => app.FeatureDock?.BeginDockKeyboard()) { FullDockOnly = true },
            new("screentext", Text("HotkeysScreenTextName"), new(AltShift, 'T'), _ => ScreenTextGrab.Start())
                { Switch = new(Text("HotkeysScreenTextName"), s => s.ScreenTextHotkey, (s, on) => s with { ScreenTextHotkey = on }, true, "IconClipboard") },
            // Capture Studio: no keys until the person records some.
            new("capturearea", Text("SysCmd_CaptureArea"), null, _ => CaptureEditorWindow.Capture(CaptureKind.Area)),
            new("capturewindow", Text("SysCmd_CaptureWindow"), null, _ => CaptureEditorWindow.Capture(CaptureKind.Window)),
            new("capturescreen", Text("SysCmd_CaptureScreen"), null, _ => CaptureEditorWindow.Capture(CaptureKind.Screen)),
            new("capturescrolling", Text("SysCmd_CaptureScrolling"), null, _ => CaptureEditorWindow.Capture(CaptureKind.Scrolling)),
            new("colorpicker", Text("HotkeysColorPickerName"), new(AltShift, 'C'), PickColor)
                { Switch = new(Text("HotkeysColorPickerName"), s => s.ColorPickerHotkey, (s, on) => s with { ColorPickerHotkey = on }, true, "IconPipette") },
            new("quiet", Text("QuietTitle"), new(AltShift, 'Q'), _ => Notifications.QuietMode.Toggle())
                { Switch = new(Text("QuietTitle"), s => s.QuietHotkey, (s, on) => s with { QuietHotkey = on }, true, "IconMoon") },
            new("standby", Text("StandbyTitle"), new(AltShift, 'S'), _ => StandbyWindow.Toggle())
                { Switch = new(Text("StandbyTitle"), s => s.StandbyHotkey, (s, on) => s with { StandbyHotkey = on }, true, "IconMoon") },
            // Picture in picture: no keys until the person records some.
            new("pip", Text("Pip_ShortcutToggle"), null, app => app.Pips.Toggle(WindowCommands.Target(app.FeatureDock?.WindowBehindKeys ?? 0))),
            new("pipclick", Text("Pip_ShortcutClick"), null, app => app.Pips.ToggleClickThrough()),
            // Desktop shelves: their windows never take the focus by a click, so this is the keyboard's way to them.
            new("shelves", Text("DeskShelfShortcut"), null, app => app.DeskShelves?.FocusShelves()) { While = s => s.DeskShelves?.Enabled == true },
            // The desktop widgets above every window: no keys until the person records some.
            new("dashboard", Text("DeskDashboardShortcut"), null, app => app.FeatureDock?.ToggleDashboard()) { FullDockOnly = true }
        ];
        // Ctrl+Alt+Shift+1…9: widget profiles (Ctrl+Alt alone is AltGr, which types # $ { [ on Turkish keyboards).
        for (var i = 0; i < 9; i++)
        {
            var index = i;
            all.Add(new("profile" + (i + 1), () => $"{UiText.Get("ProfileCaption")} {index + 1}", new(CtrlAlt | KeyChord.Shift, '1' + index),
                app => SwitchProfile(app, index)) { FullDockOnly = true });
        }
        all.AddRange(
        [
            new("showdesktop", Text("HotAction_showdesktop"), null, _ => ShowDesktop()),
            new("desktops", Text("HotAction_desktops"), null, app => DesktopsOverviewWindow.Toggle(Windows(app))),
            new("quicknote", Text("HotAction_quicknote"), null, app => app.FeatureDock?.NewQuickNote()) { FullDockOnly = true },
            new("lock", Text("HotAction_lock"), null, _ => WindowsCommands.Run(WindowsCommands.All.First(c => c.Id == SystemCommandId.Lock))),
            // Start is a tap on the Windows key and Alt+Tab is held down: neither is a shortcut of this kind, so these two only add one.
            new("start", Text("HotkeysStart"), null, app => app.OpenKeyboardStart(dockhaven: true))
                { Switch = new(Text("HotkeysStartSwitch"), s => !s.UseWindowsStart, (s, on) => s with { UseWindowsStart = !on }, false) },
            new("alttab", Text("HotkeysAltTab"), null, _ => AltTabSwitcher.OpenFromShortcut())
                { Switch = new(Text("AltTabSetting"), s => s.AltTabSwitcher, (s, on) => s with { AltTabSwitcher = on }, false) },
            // The held key shows the sheet without the keyboard; this one, if recorded, opens it ready for typing.
            new("shortcutsheet", Text("ShortcutSheetShortcut"), null, _ => ShortcutSheetWindow.Toggle()) { While = s => s.ShortcutSheet?.Enabled == true }
        ]);
        // Mars: the key that opens the ring, and the box's own keys. All of them only once a provider is set.
        static bool Mars(DockSettings s) => s.Mars is { } mars && Ai.Mars.IsProvider(mars.Provider);
        ShortcutAction BoxKey(string id, string title, char key) =>
            new(id, Text(title), new(CtrlAlt, key), app => app.Shortcuts?.BoxKey(id)) { While = Mars, BoxKey = true };
        all.AddRange(
        [
            new("mars", Text("MarsShortcut"), new(CtrlAlt, 0x20 /* Space */), MarsSession.Toggle) { While = Mars },
            BoxKey("marscopy", "MarsCopyKey", 'C'),
            BoxKey("marsreplace", "MarsReplaceKey", 'V'),
            BoxKey("marsfollowup", "MarsFollowUpKey", 'F'),
            BoxKey("marstranslate", "MarsTranslateReadKey", 'T'),
            BoxKey("marsread", "MarsReadKey", 'R')
        ]);
        // The window commands: no keys until the person records some.
        all.AddRange(WindowCommands.All.Select(command => new ShortcutAction(command.ShortcutId, () => command.Name, null,
            app => WindowCommands.Run(command.Id, WindowCommands.Target(app.FeatureDock?.WindowBehindKeys ?? 0))) { YieldsToFancyZones = true }));
        // Tiling: keys only while a display is switched on. Pause alone has keys of its own.
        all.AddRange(Tiling.TilingCommands.All.Select(command => new ShortcutAction("tiling" + command.Id, Text(command.TitleKey),
            command.Id == "pause" ? new(CtrlAlt | KeyChord.Shift, 'P') : null, app => app.TilingCommand(command.Id))
            { While = s => s.Tiling?.On == true }));
        return all;
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    /// <summary>
    /// Show desktop, as Win+D does it: the message goes straight to Explorer's taskbar, which also works while the keys of a shortcut
    /// are still held. Without that taskbar, Win+D itself (Windows has no supported call for it).
    /// </summary>
    private static void ShowDesktop()
    {
        if (TrayHost.FindExplorerTaskbar() is var taskbar and not 0 && PostMessage(taskbar, 0x0111 /* WM_COMMAND */, 407 /* toggle desktop */, 0))
            return;
        const byte win = 0x5B, d = 0x44;
        const uint up = 0x2;
        keybd_event(win, 0, 0, 0);
        keybd_event(d, 0, 0, 0);
        keybd_event(d, 0, up, 0);
        keybd_event(win, 0, up, 0);
    }

    internal static ShortcutAction? ById(string? id) => All.FirstOrDefault(action => action.Id == id);

    /// <summary>The row's keys: the recorded ones, else the built-in ones.</summary>
    internal static KeyChord? ChordOf(DockSettings settings, ShortcutAction action)
    {
        if (settings.Hotkeys?.Keys?.TryGetValue(action.Id, out var text) != true) return action.Default;
        return KeyChord.TryParse(text, out var chord) ? chord : null;
    }

    /// <summary>
    /// Every row in table order with who gets which keys: the recorded shortcuts are handed out first, then the built-in ones, and a row
    /// that comes too late says who has its keys. A row that is switched off, or that this dock cannot run, takes none.
    /// </summary>
    internal static IReadOnlyList<ShortcutBinding> Resolve(DockSettings settings, bool fullDock)
    {
        var rows = All.Select(action => new ShortcutBinding(action, ChordOf(settings, action),
            settings.Hotkeys?.Keys?.ContainsKey(action.Id) == true,
            (fullDock || !action.FullDockOnly) && (action.While?.Invoke(settings) ?? true) && (action.Switch is not { Gates: true } gate || gate.Get(settings)), null)).ToArray();
        var owners = new Dictionary<KeyChord, string>();
        foreach (var custom in new[] { true, false })
            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                if (row.Custom != custom || !row.On || row.Chord is not { } chord) continue;
                // A key of the box is taken only while the box is open (ShortcutHost.Sync): it keeps no other shortcut from its keys.
                if (owners.TryGetValue(chord, out var owner) && !(ById(owner)!.BoxKey && !row.Action.BoxKey))
                    rows[i] = row with { TakenBy = owner };
                else owners[chord] = row.Action.Id;
            }
        return rows;
    }

    /// <summary>The other rows that have these keys now, switched on or not: what the user is told before saving.</summary>
    internal static IEnumerable<ShortcutAction> Users(DockSettings settings, KeyChord chord, string exceptId) =>
        All.Where(action => action.Id != exceptId && ChordOf(settings, action) == chord);

    /// <summary>
    /// The settings with these keys recorded for one row. Another row that had recorded the same keys loses them; a built-in shortcut is
    /// only passed over while the keys are taken. A switched-off row is switched on, or the new keys would do nothing.
    /// </summary>
    internal static DockSettings Assign(DockSettings settings, string id, KeyChord chord)
    {
        var action = ById(id) ?? throw new ArgumentException("Unknown shortcut " + id, nameof(id));
        var keys = new Dictionary<string, string>(settings.Hotkeys?.Keys ?? []);
        foreach (var (other, text) in keys.ToArray())
            if (other != id && text == chord.ToString()) keys[other] = "";
        if (chord == action.Default) keys.Remove(id);
        else keys[id] = chord.ToString();
        if (action.Switch is { Gates: true } gate) settings = gate.Set(settings, true);
        return With(settings, keys);
    }

    /// <summary>The settings with the built-in keys back on one row.</summary>
    internal static DockSettings Reset(DockSettings settings, string id)
    {
        var keys = new Dictionary<string, string>(settings.Hotkeys?.Keys ?? []);
        return keys.Remove(id) ? With(settings, keys) : settings;
    }

    private static DockSettings With(DockSettings settings, Dictionary<string, string> keys) =>
        settings with { Hotkeys = (settings.Hotkeys ?? new()) with { Keys = keys.Count == 0 ? null : keys } };

    /// <summary>The keys to show beside a command, or null when the shortcut does not work (off, cleared, or another row has its keys).</summary>
    internal static KeyChord? Shown(string id, DockSettings? settings = null) =>
        Resolve(settings ?? (System.Windows.Application.Current as App)?.LoadedPreferences?.Current ?? new(), fullDock: true)
            .FirstOrDefault(row => row.Action?.Id == id && row.Active).Chord;

    /// <summary>A tip that names its shortcut: <paramref name="key"/> with the keys in it, or <paramref name="plain"/> when there are none.</summary>
    internal static string Tip(string id, string key, string plain, DockSettings? settings = null) =>
        Shown(id, settings) is { } chord ? UiText.Format(key, chord.Display) : plain;

    /// <summary>Runs an action by its id; an id that is not in the table ("none") does nothing.</summary>
    internal static void Run(string id)
    {
        if (ById(id) is { } action && System.Windows.Application.Current is App app) action.Run(app);
    }

    private static IReadOnlyList<Models.TrackedWindow> Windows(App app) => app.FeatureDock?.OpenWindows ?? app.Tracker?.Snapshot ?? [];

    private static void Save(App app, WidgetSettings widgets)
    {
        var preferences = app.FeaturePreferences;
        if (preferences.Save(preferences.Current with { Widgets = widgets }) is not { } error) return;
        AppLog.Write("Shortcut: " + error);
        Ui.ShowHud("IconKeyboard", error);
    }

    private static void PickColor(App app) => ColorsWidget.PickColor(hex =>
    {
        var options = app.FeaturePreferences.Current.WidgetOptions;
        ColorsWidget.Copy(ColorTools.Format(hex, options.ColorFormat));
        Save(app, ColorsWidget.Remember(options, hex));
    });

    private static void SwitchProfile(App app, int index)
    {
        var options = app.FeaturePreferences.Current.WidgetOptions;
        if (index >= options.EffectiveProfiles.Count) return;
        if (index != options.EffectiveActiveProfile) Save(app, options.SwitchProfile(index));
        Ui.ShowHud("IconPerson", options.EffectiveProfiles[index].Name);
    }
}
