# Global menu bar spike (1.1.9, feature 14)

Result: left out.

Method: for each window open on the test PC, `GetMenu` (classic Win32 menu) and a UI Automation search for MenuBar controls.

| App type | Win32 menu | UIA MenuBar |
|---|---|---|
| Notepad (Windows 11) | none | yes (1) |
| Brave (Chromium) | none | none |
| Electron app | none | none |
| WhatsApp, Settings, shell hosts | none | none |

Reading: modern apps draw their own menus. Only apps that expose a real UIA MenuBar can be mirrored, and clicking a mirrored item needs InvokePattern on each. Chrome/VS Code/Electron would need their own integrations. Office and Explorer (ribbon, command bar) were not open. Never inject into other processes.

If it is revisited: start from UIA MenuBar only, keep a per-app allow list, off by default.
