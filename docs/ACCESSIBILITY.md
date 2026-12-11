# Screen reader and keyboard use

Dockhaven names its controls for screen readers (Windows Narrator, NVDA, JAWS) and lets the keyboard reach and run them. Nothing looks different.

## What is labelled

| Area | What a screen reader reads | Keyboard |
|---|---|---|
| Dock | Each pin, running app and button by its name (existing) | `Alt+Shift+D` puts the keys on the dock; arrows or Tab move, Enter or Space opens, the menu key opens the menu, Esc goes back |
| Widgets (about 30 tiles) | The tile's name ("Clock", "File Shelf"…); icon-only buttons by their tooltip; boxes by their tooltip or hint | Tab reaches tiles and buttons; Enter or Space on a clickable tile does what a click does |
| Widget cards (popups) | Every button, box and tile in the card, named when the card opens | Tab, Enter, Space |
| Volume slider (Quick controls) | "Volume" with the percent | Arrow keys change it in 2% steps |
| Wi-Fi, Bluetooth, battery (Quick controls) | "Wi-Fi", "Bluetooth", "Battery and power" with the state | Tab, Enter |
| Start menu | Search box, All apps, Back, Recent and every app (existing and added) | Type to search, arrows, Enter |
| All apps grid (`Ctrl+Alt+Down`) | Search box, sort button, category chips, every icon by app name, folder name box. The icon the arrow keys reach is read aloud | Arrows move, Enter opens, Tab changes category, Enter or Space on chips and the sort button |
| Edge panels (Notifications, Control Center…) | Their small buttons ("Show less", "Clear") by tooltip or text | Tab, Enter, Space |

New texts are written in Turkish, English and Arabic and machine translated into every other language (`A11yVolume`).

## How the names are found

`Services/ScreenReader.cs` does it for code-built controls. A control without a name takes, in this order: its tooltip, the first text inside it, the name of the tile it sits in. A clickable tile (hand cursor, no button) becomes tab-reachable and answers Enter and Space, but only when it reacts to a click and not to dragging, so a slider is never "clicked" by the keyboard.

## Test it with Narrator

1. Turn Narrator on: `Win+Ctrl+Enter`.
2. Press `Alt+Shift+D`. Narrator reads the first dock item. Press Tab and the arrow keys: each pin and widget is read by name. Press Enter on a widget: its card opens; Tab through its buttons and listen for names, not "button".
3. Press `Esc`, then open the Start menu with the Start key or its dock icon. Tab to the search box ("Search apps and settings"), type, press Down, then Enter.
4. Press `Ctrl+Alt+Down` for All apps. Narrator reads "Search". Press Down or Right: it reads each app name. Press Tab: it reads the category. Move to the sort button with Shift+Tab and press Enter or Space.
5. In Quick controls, Tab to "Volume" and press Left or Right: the percent changes and is read.
6. Switch the language (Settings, search "Türkçe" or "العربية") and check the names follow.

Checks that run without Narrator: `dotnet test Tests/Dockhaven.Tests.csproj -c Release` builds every widget and fails if a button, box or clickable tile has no name, or if two controls in one tile only share the tile's name.

## Known limits

- The names of controls inside a widget card are filled when the card opens, from tooltips and text. A control with neither falls back to its tile's name.
- Narrator on a custom tile says its name but not "button" (the tile is not a real button).
- Tested here with automation properties, not with a screen reader running.
