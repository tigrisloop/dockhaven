# Screen reader and keyboard use

Dockhaven names its controls for screen readers (Windows Narrator, NVDA, JAWS) and lets the keyboard reach and run them.

## What is labelled

| Area | What a screen reader reads | Keyboard |
|---|---|---|
| Dock | Each pin, running app and button by its name (existing) | `Alt+Shift+D` puts the keys on the dock; arrows or Tab move, Enter or Space opens, the menu key opens the menu, Esc goes back |
| Top island and its live cards (when switched on) | The bell and player buttons and the volume by name; each card by its title and time left; new, changed and ended cards are announced without interrupting | `Alt+Shift+D`, then I on a dock item; Tab moves between cards and buttons, Esc goes back |
| Widgets (about 30 tiles) | The tile's name ("Clock", "File Shelf"…); icon-only buttons by their tooltip; boxes by their tooltip or hint | Tab reaches tiles and buttons; Enter or Space on a clickable tile does what a click does |
| Widget cards (popups) | Every button, box and tile in the card, named when the card opens | Tab, Enter, Space |
| Volume slider (Quick controls) | "Volume" with the percent | Arrow keys change it in 2% steps |
| Wi-Fi, Bluetooth, battery (Quick controls) | "Wi-Fi", "Bluetooth", "Battery and power" with the state | Tab, Enter |
| Start menu | Search box, All apps, Back, Recent and every app (existing and added) | Type to search, arrows, Enter |
| All apps grid (`Ctrl+Alt+Down`) | Search box, sort button, category chips, every icon by app name, folder name box. The icon the arrow keys reach is read aloud | Arrows move, Enter opens, Tab changes category, Enter or Space on chips and the sort button |
| Quick Search | Selected result name, file or app type, and a named actions button | Arrows select, Enter opens, Shift+F10 opens available actions, and Tab reaches individual results |
| Settings | Named switches, choices and previews with keyboard-accessible Apply and Cancel buttons | Tab moves between controls and Enter activates buttons |
| Alt+Tab grid | Window title and application name in the searchable grid | Hold Alt after Alt+Tab and press F. Type to filter, Tab to monitor scope, or Down and Enter to choose a window |
| Edge panels (Notifications, Control Center…) | Their small buttons ("Show less", "Clear") by tooltip or text | Tab, Enter, Space |

## New in 1.2.1

Built and looked at by tests only. **Nobody has listened to these with Narrator yet**; the steps to do that are in [tester-sheet-narrator.md](tester-sheet-narrator.md).

| Surface | What a screen reader reads | Keyboard, Esc and focus |
|---|---|---|
| Settings pages of the new features | Every switch, list, box and button by name; a switch also says on or off | Tab follows the shown order, row by row |
| Settings, Keyboard: shortcut rows | Action name with its keys, its switch and Reset; warnings are announced | Name, switch, keys, Reset. Esc stops recording; the focus stays on the row |
| Dock alert dot | "App name, Needs your attention" (a counted notification says the count instead) | As the dock |
| Mars ring | Each action by name, its number key and where the text goes | Arrows, Home, End, 1 to 9, Enter; Esc closes |
| Mars answer and chat | Boxes and buttons by name; the state of a request is announced; the microphone's name changes between Speak and Stop | Tab goes box, microphone, Send, Stop; Esc closes |
| File preview and Quick Look | Window title with the file name, the named buttons, messages announced | Previous, Next, Play, the preview, then the buttons under it; Esc closes (Space too in Quick Look) |
| Picture in picture | The window's name says which window it copies | Click it, then the menu key or Shift+F10; Esc closes |
| Shortcut sheet | Search box by name; the first match is announced after a pause in typing | Up, Down, Page Up, Page Down; Esc closes. While the key is only held, the sheet takes no keyboard |
| Quick Search views, pins and recent | Tabs by name with their state and Ctrl+1 to Ctrl+4; a switch by key is announced | Alt+1 to Alt+9 open pins; Delete on an empty box clears recent searches |
| Island live cards | Card title and time left; new, changed and ended cards are announced, not each second | As in the table above |
| Battery health view | "Reading", then the wear of each battery, announced once | The focus goes to Back and returns to Battery health |
| Project button (Control Center) | Menu with the current display mode checked; the countdown is read when it opens and once at 5 seconds | Menu keys; Esc in the question goes back to the old setup |
| Quick Note corner | The tile is named "Quick note" | The tile never takes the keyboard. Keyboard users record the "Quick note" shortcut instead |
| Rounded corners, click rings, pointer finder | Nothing: decoration only | None |

Three further surfaces are added to the release after this pass and were not checked by it: tiling (Settings and shortcuts), desktop shelves (its ticket describes the keyboard way in) and the capture editor with pinned captures (its ticket says the region and window picker does not tell Narrator which window is highlighted).

New texts are written in Turkish, English and Arabic and machine translated into every other language (`A11yVolume`).

## How the names are found

`Services/ScreenReader.cs` does it for code-built controls. A control without a name takes, in this order: its tooltip, the first text inside it, the name of the tile it sits in. A clickable tile (hand cursor, no button) becomes tab-reachable and answers Enter and Space, but only when it reacts to a click and not to dragging, so a slider is never "clicked" by the keyboard.

## Test it with Narrator

1. Turn Narrator on: `Win+Ctrl+Enter`.
2. Press `Alt+Shift+D`. Narrator reads the first dock item. Press Tab and the arrow keys: each pin and widget is read by name. Press Enter on a widget: its card opens; Tab through its buttons and listen for names, not "button".
3. Press `Esc`, then open the Start menu with the Start key or its dock icon. Tab to the search box ("Search apps and settings"), type and press Down. Listen for the selected result, then press Enter to open it.
4. Press `Ctrl+Alt+Down` for All apps. Narrator reads "Search". Press Down or Right: it reads each app name. Press Tab: it reads the category. Move to the sort button with Shift+Tab and press Enter or Space.
5. In Quick controls, Tab to "Volume" and press Left or Right: the percent changes and is read.
6. In Settings, Tab to Time format in General and check for a visible focus outline. Tab through the Appearance gallery and monitor setup, then use Esc to cancel. Check visible focus and text at Windows 100% and 200% display scaling and with a light theme.
7. Enable the Alt+Tab grid, hold Alt after pressing Tab and press F. Release Alt, type a title, press Down and Enter, and check the intended window takes focus.
8. Switch the language (Settings, search "Türkçe" or "العربية") and check the names follow.

Checks that run without Narrator: `dotnet test Tests/Dockhaven.Tests.csproj -c Release` builds every widget and fails if a button, box or clickable tile has no name, or if two controls in one tile only share the tile's name. `ScreenReaderSurfaceTests` does the same for the Settings pages of the features, the Mars windows, the file preview, the Quick Note tile and the Project menu, and also fails when Tab goes against the shown order. Desktop widgets are only laid out by the tests: their names are not checked.

The tests also check that primary and secondary text meet a [4.5:1 contrast ratio](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html) against the solid dock, tile and popup colors in each appearance preset. The desktop smoke test checks that Start exposes the arrow-selected result through UI Automation, that Settings shows labelled keyboard focus on Time format, and that Alt+Tab Grid Search activates a filtered window with the keyboard. It passed on a Windows display at 200% scaling.

## Known limits

- The names of controls inside a widget card are filled when the card opens, from tooltips and text. A control with neither falls back to its tile's name.
- Narrator on a custom tile says its name but not "button" (the tile is not a real button).
- The preset contrast check covers solid colors. Glass and wallpaper backdrops vary with desktop content. The full Narrator walkthrough remains open.
- Where the focus goes after a Mars, preview or picture-in-picture window closes is Windows' choice; no test can show it.
