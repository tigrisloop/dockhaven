## Which file should I download?

**New install:** Download [Dockhaven for Windows](https://github.com/tigrisloop/dockhaven/releases/download/v1.2.1/tigrisloop.Dockhaven-win-Setup.exe). It installs for your Windows account and handles future updates.

**Already using Dockhaven 1.2.0?** Open **Settings → About → Check for updates**. With automatic updates on, it installs by itself.

**Still on 1.1.x or a copy from `Dockhaven-Setup`?** You are not offered this update. Exit the old Dockhaven, run the setup above, then uninstall the old entry in **Installed apps** (choose **No** if it asks to delete your data) and turn **Start at sign-in** on again in Settings.

The setup is not code signed, so Windows SmartScreen may warn about it. This release has no portable download.

See the [README](https://github.com/tigrisloop/dockhaven/blob/v1.2.1/README.md#install) for installation instructions.

## Full changelog

### Added
- Weather temperatures can be shown in Celsius or Fahrenheit (Settings, Widgets). Automatic follows the Windows region.
- The top island can be switched on again (Settings, Widgets, Live activities in the island; off by default). It shows live cards for the focus timer and countdowns, follows the same player as the music card, and works with the keyboard (Alt+Shift+D, then I) and a screen reader.
- Record your own shortcut for every action in Settings, Keyboard. Conflicts with Windows, other apps and other actions are shown before saving, and each row can be reset.
- Custom dock icons, and the pictures for Start, All apps and Notifications, accept macOS .icns files (with PNG pictures inside, up to 10 MB).
- Rounded screen corners on every display (Settings, off by default). They let clicks through, are left out of screenshots and step aside for full-screen apps.
- Attention bounce: when an app flashes its taskbar button, its dock icon bounces once and keeps its dot until you look (Settings, off by default).
- Public holidays on both calendars: choose a country in Settings and its days get a ring and their name. Off by default; only the country and the year are sent, to Nager.Date.
- Battery health in the battery card: wear, charge cycles, capacity now and when new, the last months, and where the maker's charge limit is.
- Project button in Control Center: PC screen only, duplicate, extend or second screen only. The new setup goes back by itself after 15 seconds unless you keep it, also when Dockhaven closes or crashes meanwhile.
- Quick Search is a smart calculator: units, currencies (one table of rates a day, with the Iraqi dinar), the time in other cities, days between dates and percentages. A comma before three digits separates thousands, any other comma is a decimal point.
- Quick Look: preview the selected file with Space in File Explorer and on the desktop, close it with Space or Esc (Settings, off by default). It leaves Space to PowerToys Peek when that is on.
- Menu search: type > in Quick Search to find and run a menu, ribbon or toolbar command of the app in front.
- Click the wallpaper to see the desktop: every window slides aside, and another click, or switching to a window, brings each back to its exact place (Settings, off by default).
- Mouse tools (Settings, all off by default): shake the mouse or press Ctrl twice to find the pointer, hide it while typing, a ring where you click, and an action for the middle, back and forward buttons.
- Window commands in Quick Search and as optional shortcuts: halves, thirds, centre, almost maximize, next display, restore, maximize all and minimize others. Keys that FancyZones uses are left to it.
- Text snippets: type a keyword such as ;addr in any app and it becomes your saved text, with the date, the time, the clipboard and a place for the cursor. Ctrl+Z brings the keyword back. Nothing expands in password fields, and nothing you type is kept (Settings, off by default).
- Keep windows inside the screen: a window dropped, or opened, partly under a dock or off the screen slides back into view (Settings, off by default).
- Mars, in place of Ask AI: select text in any app, press Ctrl+Alt+Space, and translate, explain, rewrite, fix or summarize it with the AI provider you choose (Ollama or LM Studio on this PC, or your own key). It can read text from the screen, chat and read aloud, and an optional download lets you speak to it without your voice leaving the PC. Off until you set a provider; text is sent only after you pick an action.
- Quick Search finds files by name and by content from the Windows index, from Everything when it runs, and optionally from Dockhaven's own list of names; a file opens in the preview first, Ctrl+Enter opens its app; folders can be left out (Settings).
- When the displays change (docking, a projector, sleep, a monitor off), windows go back to where they were the last time the same displays were connected (off at first; Settings, Windows). Issue 7 stays open for more testing.
- Picture in picture for any window: a small live copy of a window, or of a part of it, stays in a corner on top, with opacity and click-through (dock icon menu, or a shortcut you record).
- Shortcut sheet: hold the Windows key (or right Ctrl) to see Dockhaven's shortcuts and the menu shortcuts of the app in front, with a search box (off at first; Settings, Keyboard).
- Win+1 to Win+9 open or switch to the dock's items while the dock replaces the taskbar; with Shift a new window (off at first; Settings, Keyboard).
- Quick Search: up to nine pinned results under the box (Alt+1 to Alt+9), recent searches (off at first, cleared with one key), Ctrl+1 to Ctrl+4 for apps, files, actions and the clipboard, and a file can be dragged out as a copy.
- Rules for each app's windows: where its first window opens (display and place), how see-through it is, and always on top. Settings > Windows. Off until you add a rule.
- Desktop shelves: tidy the desktop into boxes that hold shortcuts or show a folder. Roll them up, move them, reach them with the keyboard; your files stay where they are. Settings > Tools. Off by default.
- Screen capture with an editor: capture an area, a window, the whole screen or a long page that scrolls; add arrows, text, numbered steps and highlights, blur or cover private details for good, then copy, save or pin the picture on the screen. From Quick Search or a shortcut you record.
- Tiling (Settings, off at first): windows arrange themselves on the displays you choose, in columns, rows, halves of halves or one at a time, with gaps, shortcuts and a pause key (Ctrl+Alt+Shift+P). A window you move by hand stays where you put it, and switching off puts all windows back.
- App updates: update all of them with progress, stop after the current one, see an app's terms before accepting, and an optional weekly check that only tells you.
- Storage window: the largest folders, old downloads, temp files and the Recycle Bin, with deletes to the bin only for what you tick.
- Pick which player the island and media keys control, and set a sleep timer that fades out and pauses.
- Live Activities: the island shows music, file transfers, and, if you switch them on, downloads and Claude Code activity.
- Uninstall apps and then clear their leftovers: a list with confidence levels, a registry backup first, files go to the Recycle Bin, and nothing is ticked for you.
- Screen time: time per app for today and the last seven days, optional daily limits with a gentle reminder, kept only on this PC. Off until you switch it on.
- A music visualizer in the island, off by default, with its sound levels computed in Rust. Nothing is captured while it is hidden or the music is paused, and no sound is stored.
- Screenshot history, off until you switch it on: captures you make are kept on this PC and can be found in Quick Search by the text in them. Apps you excluded are never kept, and one click clears it all.
- Resize, convert, compress and clean pictures, and convert or trim videos, from the file preview, Quick Look or a pinned file. The original stays unless you choose to replace it.
- Connection doctor: from the internet widget, a step-by-step check of the adapter, router, DNS, internet and sign-in pages, with fixes that ask first.
- Startup apps: see what starts with Windows and switch entries off and on again from the same page. Nothing is deleted, and entries for the whole PC ask for an administrator.
- System monitor: GPU load, disk activity and temperature where Windows gives them, a small processor graph in the island, and alerts that name the busiest app. Alerts are off until you switch them on.
- The music card and island sliders move Spotify's own volume where they can reach it, and the computer's volume otherwise.
- Theme gallery: download, update and remove themes from a gallery you point Dockhaven to. Every download is checked against its size and fingerprint, and you choose Keep or Undo.
- Widget dashboard: one shortcut dims the screen and shows your desktop widgets above every window; Esc or a click closes it.
- Settings sync through a folder you pick, such as OneDrive: it asks which side to keep when both changed, and notes, keys, private paths and anything that hooks input stay on each PC.
- Automations: when a time, app, display, Wi-Fi network, battery level, USB device, focus session or prayer time comes, switch the dock profile, theme, workspace, volume or keep-awake, or open an allowed shortcut. Rules from a backup arrive switched off.
- What's new after an update and a short tour for new users, both skippable and reopened from About or Settings.

### Changed
- Quick Search looks in all its sources at once and never holds up typing; a key pressed early waits for the results. A script or a file on a network in the results opens its folder instead of running. On small screens the list scrolls.
- One keyboard hook and one mouse hook for the whole app. The hooks for the Windows key and the volume keys are gone while their features are off.
- Turkish: about 165 texts that still showed English or read oddly are translated properly, and two Arabic ones are corrected. Desktop widgets show more texts in the other languages.
- Quick Search and the Start menu put what you use most first among equally good name matches, as the app screen already did. One switch turns it off, and one button clears what Dockhaven counted (Settings).
- Release builds can be code signed once a certificate is set up (releases are still unsigned). Dockhaven Recovery now shows its name and version in its file properties.
- Screen readers and keyboard: Tab follows the shown order in shortcut rows, Mars and the file preview, and the dock's alert dot and Quick Search's views are read out.
- File icons and thumbnails are loaded by a separate small helper written in Rust, so a crashing add-on from another program can no longer take the dock down with it.

### Fixed
- Background work inside Dockhaven now really runs in Windows' efficiency mode. The live dock glass and the app list stay at normal speed.
- Restoring a backup could lose the desktop widgets and other restored settings, because the closing dock saved its old ones over them. A restore that fails half way, or whose restart is refused, is now undone, and Settings says so.
- A new install is asked once whether Dockhaven starts at sign-in and replaces the Windows taskbar. 1.2.0 never showed the question.
- The clipboard widget also skips items that a program keeps out of the Windows clipboard history, such as passwords from some password managers.
- Online calendar events show on the right day and hour, across time zones and clock changes. Cancelled dates of a repeating event no longer show, and rules such as "last Friday of the month" work.
- End process no longer closes apps that were started from the program, such as apps opened from File Explorer or a terminal.
- A voice memo is saved before Dockhaven closes or Windows signs out, and no update restarts Dockhaven while recording.
- Clipboard history no longer misses copies made while the dock or top bar is hidden.
- Phone link no longer cuts off a long transfer.
- Every end of the dock is now written to app.log with its reason, and a run that was cut off is reported at the next start. An installer that closes the dock can start it again, and a cancelled shutdown or sign-out no longer closes it. Notes keep what was typed in the last moment before the dock closes.
- Restoring a backup no longer erases what the backup leaves out (notes, to-dos, sticky notes, recent apps, calendar link, recordings folder, MCP and Ask AI settings), and takes no network path from it. A settings file that cannot be read is no longer replaced without a copy. Backups now also hold hidden apps, app categories and the wallpaper library.
- Tray icons of apps that ask where their icon is before they react to a click (such as apps made with Tauri) no longer ignore the click. Switching the taskbar replacement off and on again can no longer end the dock.
- Minimize all (Win+M and similar) no longer takes the docks, the top bar, the island or the desktop widgets away: they come back at once, without taking the focus.
- Smart auto-hide looks at the windows of the dock's own display: a click on another display no longer brings the dock over a maximized window (issue 7).
- Dockhaven notes in its own log when its window thread hangs for a second and what it was doing, and the problem report draft names the last one. Nothing private is in it.
- A backup with a value Dockhaven cannot read is refused as a whole. It could leave the dock with default settings before.
- Online calendars: changing the address removes the old events at once, a cancelled date is also recognised when the calendar leaves out its start time, and very large answers are refused.
- The dock is centred again after you move it from a side edge of the screen. It stayed a little to one side.
- About no longer says "Not installed" for a copy that the current setup installed.

### Removed
- The compact-only dock mode and its small Settings window; the full dock always runs on the main display, and other displays keep their compact docks. Someone who ran compact only finds those pins on the full dock (after any it already had), on the same screen edge, and a running dock effect moves to Settings. Closing the dock (Alt+F4) now brings it back.
- "Modern app icons" (Simple Icons logos for popular apps and sites in the dock). Apps show their own icon, the macOS icon pack or your custom icon.
- Hot corners (holding the pointer in a screen corner to run an action). The actions stay: record a shortcut for them in Settings, Keyboard, or put one on a mouse button (Settings, Mouse tools). Quick Note opens that way too.
- Plugins: the settings row, their Quick Search entries and the plugin guide. Saved workspaces stay. Plugin files you added are left where they are.
- The Dockhaven MCP server and its settings row. An AI app still set to run `Dockhaven.exe --mcp` gets nothing: it exits at once.
- The older setup (`Dockhaven-Setup-<version>.exe`) and the in-app move from it. Dockhaven 1.1.x is no longer offered an update: run the new setup, then uninstall the old entry in Installed apps.
- Parts of .NET that only serve a debugger or a crash dump: the installed folder is a few MB smaller.
