# Input hooks

One low-level keyboard hook and one low-level mouse hook for the whole app, in `Services/InputHooks.cs`, on a thread of their own. No other file may call `SetWindowsHookEx` (a test checks it).

## Using it

`InputHooks.Shared.Keyboard(user)`, `.Mouse(user)` or `.LeftButton(dispatcher, down, up)`; dispose what comes back to stop. Subscribe only while the feature is on: the first user installs the hook, the last one removes it and ends the thread.

A user runs on the hook thread. It reads memory, decides whether to swallow, queues the work and returns. No `WindowFromPoint`, no UI Automation, no WPF: keep what you need (a rectangle, a switch) up to date from your own thread. An ordinary event must allocate nothing, so put a lambda that captures into a method of its own.

## Rules of the host

- Every user sees every event, also one another user swallows; any one of them swallows it.
- A swallowed button press takes its release with it, even if the user left in between. A press that passed keeps its release.
- Keys have no such pairing: a user that swallows a press remembers to swallow the release (see the Alt+Tab switcher).
- Dockhaven's own input (`WindowsStartKey.InputMarker`) reaches nobody.
- The hooks are installed again after sleep and unlock: Windows silently drops a hook that was too slow.

## Who uses it

Windows key (`Services/WindowsStartKey.cs`), volume keys (`Services/VolumeKeys.cs`), Alt+Tab (`AltTabSwitcher.cs`), Minimize button (`Services/CaptionGenie.cs`, `MainWindow.TitleBarGenie.cs`), wheel over the music card (`Widgets/MediaWidget.Wheel.cs`), Space in Explorer (`Services/QuickLookHost.cs`, [quick-look.md](quick-look.md)), the mouse tools ([mouse-tools.md](mouse-tools.md)), the held key of the shortcut sheet ([shortcut-sheet.md](shortcut-sheet.md)), text snippets (`Services/SnippetHost.cs`, keyboard and mouse; see [text-snippets.md](text-snippets.md)), Win+number for dock items (`Services/DockNumberKeys.cs`, [number-keys.md](number-keys.md)), the media keys while a player is picked by hand (`Services/PlayerChoice.cs`, [player-and-sleep-timer.md](player-and-sleep-timer.md)).
The click on the wallpaper (`DesktopClicks` in `Services/DesktopReveal.cs`) is one too; it never swallows.

## Traps

- The Windows key sends its mask keys from inside the callback. That is what lets Start take the focus; do not queue it.
- The Minimize button watch looks at the window under the pointer after the press has been passed on. If the window thread is very busy, a fast click can be over before it looks, and the window then minimizes without the animation.
