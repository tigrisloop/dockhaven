# Quick Search and the settings catalog

**What it does.** One list of Windows Settings pages, Control Panel items and Windows tools (`Services/SettingsCatalog.cs`) feeds both Quick Search (`Overlays.cs`, through `Services/QuickSearchActions.cs`) and the Start menu search (`StartMenuWindow.xaml.cs`).

**The search engine.** `Services/QuickSearchEngine.cs` has one `IQuickSource` each for calculator, web, actions, apps,
files and window commands (which act on `QuickSearchWindow.WindowBefore`, the window that was in front). `QuickSearchWindow` (`Overlays.cs`) asks them on every change of the text and draws the rows. A new kind of result is a
new source, a `QuickResult` record, its place in `Merge` and a case in `QuickSearchWindow.RowFor`.

- `Find` runs off the UI thread: read only what belongs to no thread, stop when the token says so, return null for "not ready".
- Order: sum, web keyword, actions, window commands and apps by name match (actions first, shorter first, 3 and 5 at most), files, web search;
  eight rows. `Tests/QuickSearchOrderTests.cs` holds it.
- A key pressed before the answer is in waits for it (`Press`); Enter also waits for the slowest source unless a row was picked.
- A file opens through `FileSource.Opens`: what may not be launched opens its folder only.
- The calculator source also converts units, currencies, city times and dates: [smart-calculator.md](smart-calculator.md).

**Menu search (`Services/MenuSearch.cs`, `Services/ApplicationWindowMenu.cs`).** A text that starts with ">" searches the
commands of the window that was in front when Quick Search opened (`WindowBefore`), with an engine of its own: no apps, files or
web. Nothing is read, and nothing runs, until that first ">".
- That window comes from `WindowCommands.Target`, which is `NativeWindowTracker.GetCommandTarget` without the desktop, the
  taskbars and Windows' own panels: never one of Dockhaven's own; with the keyboard on the dock or the island, the one the keys
  were taken from (`MainWindow.WindowBehindKeys`); the screen itself when a hidden main window owns it, and when it has a taskbar
  button of its own. The window-command hotkeys take it the same way. Use it for anything else that acts on the program in front.
- The classic menu first. Submenus are filled with `WM_INITMENU` and `WM_INITMENUPOPUP`; each message has 200 ms, the whole read
  1.5 s. Without a menu (or with nothing that can run), UI Automation: menu items and buttons, top levels first, 2000 elements
  and 1.5 s at most, on a thread that is left behind when it is late. Title bar, documents, lists and trees are not entered.
- Read once per opening and window; a read stopped by the next key is not kept. An elevated or hung window is not read.
- A command runs from Enter or a click only. It is found again by the texts on the way to it and sent the id it has now, inside
  a menu loop (`WM_ENTERMENULOOP` ... `WM_COMMAND` ... `WM_EXITMENULOOP`; `WM_MENUCOMMAND` for a by-position menu). A UI
  Automation element is pressed only while its name is unchanged. Bringing the window forward and running happen off the UI
  thread (`MenuSearch.Run`): both wait for the other program. A hung program is not brought forward; the user is told.
- A program that builds its menus when they open (Windows 11 Notepad) lists only its top menus, and running one opens it. The
  search opens nothing while the person types: menus would pop up and Quick Search would lose the keyboard.
- Tests use windows of their own (`Tests/MenuSearchWindows.cs`). Freeze one with `Thread.Sleep`, not with a wait: a managed
  wait on an STA thread still delivers sent messages. In a menu state the high byte of a submenu is its number of entries, so
  the separator bit (0x800) counts only for an entry without a submenu.

**Order by use (`Services/AppUsage.cs`).** Inside a name-match tier the most used comes first, in Quick Search, the Start menu
and the app screen; the tier always decides first, and the order is applied before a list is cut.
- One store, `app-usage.json`: an app by its id, other entries as `action:`, `file:`, `command:`, `workspace:` (at most
  `MaxOther`, the least used one makes room). Windows' own UserAssist counts are added for apps. 2 points per counted open.
- Quick Search and the app screen count opens. The Start menu only reads.
- Scores are read once per opening, off the UI thread. One switch (`UsageRanking.Off`, on unless turned off) and one Clear
  button in Settings. Off: nothing is read or written.
- Private: never in a backup (not in `SettingsBackup.Files`), a log or the diagnostic report.

**Files.** `Services/SettingsCatalog.cs` (the list, filtering and matching), `Services/QuickSearchActions.cs` (thin wrapper for Quick Search), `StartMenuWindow.xaml.cs` (`_settings`, `SearchForm`, `Rank`), `Services/ShortcutPolicy.cs` (a catalog target is always allowed, so it can be pinned).

**Invariants.**
- Names are UiText keys `SetItem_<id>` (English in code, every language in `Assets/Lang`). A new item needs its key in `UiText.cs`, `tools/en_keys.json`, hand-written Turkish and Arabic in `tr.json` and `ar.json`, and a `translate.py --missing` run for the others.
- A target is either `ms-settings:...` or a file name that is resolved inside the Windows system folder. Nothing from user input is ever run.
- `Available()` drops pages that need a newer Windows build (`MinBuild`: 22000 = Windows 11) and tools whose file is missing (for example `gpedit.msc` on Home editions).
- Queries shorter than 2 characters or with no letter or digit find nothing.

**Traps.**
- Never run the message loop of the thread that created the test `Application`: WPF has queued `App.OnStartup` there, which
  starts the real dock in the test process. `Tests/QuickSearchHarness.cs` creates the app on a thread that ends at once.
- Without a presentation source a `ScrollViewer` ignores scroll requests; the window tests host the content in an unshown window
  handle.
- The shell's "All Control Panel Items" folder returned 0 items through `Shell.Application` in the 1.1.8 test session, so the Control Panel list is curated. Do not switch to reading it without testing on a normal desktop session.
- An alias that equals a common word (for example "mouse") beats names that merely start with it. Keep generic words on the Windows Settings page, not on the classic Control Panel twin.
- "Environment variables" opens System Properties on the Advanced tab; Windows has no direct link that a plain shell open can use.

**Open questions.** Control Panel items that have only a shell GUID (Credential Manager, Devices and Printers) are not in the list yet.
