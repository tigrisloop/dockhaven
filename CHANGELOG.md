# Changelog

## Unreleased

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
- The rounded screen corners are drawn by a small native part written in Rust, in place of four full windows per display.
- Quick Search looks in all its sources at once and never holds up typing; a key pressed early waits for the results. A script or a file on a network in the results opens its folder instead of running. On small screens the list scrolls.
- One keyboard hook and one mouse hook for the whole app. The hooks for the Windows key and the volume keys are gone while their features are off.
- Turkish: about 165 texts that still showed English or read oddly are translated properly, and two Arabic ones are corrected. Desktop widgets show more texts in the other languages.
- Quick Search and the Start menu put what you use most first among equally good name matches, as the app screen already did. One switch turns it off, and one button clears what Dockhaven counted (Settings).
- Release builds can be code signed once a certificate is set up (releases are still unsigned). Dockhaven Recovery now shows its name and version in its file properties.
- Screen readers and keyboard: Tab follows the shown order in shortcut rows, Mars and the file preview, and the dock's alert dot and Quick Search's views are read out.
- File icons and thumbnails are loaded by a separate small helper written in Rust, so a crashing add-on from another program can no longer take the dock down with it.
- The optional file-name search index is now held in Rust and takes about 40% less memory for the same names.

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
- MCP no longer writes the same error to the log every two seconds when four clients are connected.
- Every end of the dock is now written to app.log with its reason, and a run that was cut off is reported at the next start. An installer that closes the dock can start it again, and a cancelled shutdown or sign-out no longer closes it. Notes keep what was typed in the last moment before the dock closes.
- Restoring a backup no longer erases what the backup leaves out (notes, to-dos, sticky notes, recent apps, calendar link, recordings folder, MCP and Ask AI settings), and takes no network path from it. A settings file that cannot be read is no longer replaced without a copy. Backups now also hold hidden apps, app categories and the wallpaper library.
- Tray icons of apps that ask where their icon is before they react to a click (such as apps made with Tauri) no longer ignore the click. Switching the taskbar replacement off and on again can no longer end the dock.
- Minimize all (Win+M and similar) no longer takes the docks, the top bar, the island or the desktop widgets away: they come back at once, without taking the focus.
- Smart auto-hide looks at the windows of the dock's own display: a click on another display no longer brings the dock over a maximized window (issue 7).
- Dockhaven notes in its own log when its window thread hangs for a second and what it was doing, and the problem report draft names the last one. Nothing private is in it.
- A backup with a value Dockhaven cannot read is refused as a whole. It could leave the dock with default settings before.
- Online calendars: changing the address removes the old events at once, a cancelled date is also recognised when the calendar leaves out its start time, and very large answers are refused.
- The dock is centred again after you move it from a side edge of the screen. It stayed a little to one side.

### Removed
- The compact-only dock mode and its small Settings window; the full dock always runs on the main display, and other displays keep their compact docks. Someone who ran compact only finds those pins on the full dock (after any it already had), on the same screen edge, and a running dock effect moves to Settings. Closing the dock (Alt+F4) now brings it back.
- "Modern app icons" (Simple Icons logos for popular apps and sites in the dock). Apps show their own icon, the macOS icon pack or your custom icon.
- Hot corners (holding the pointer in a screen corner to run an action). The actions stay: record a shortcut for them in Settings, Keyboard, or put one on a mouse button (Settings, Mouse tools). Quick Note opens that way too.
- Plugins: the settings row, their Quick Search entries and the plugin guide. Saved workspaces stay. Plugin files you added are left where they are.
- The Dockhaven MCP server and its settings row. An AI app still set to run `Dockhaven.exe --mcp` gets nothing: it exits at once.
- The older setup (`Dockhaven-Setup-<version>.exe`) and the in-app move from it. Dockhaven 1.1.x is no longer offered an update: run the new setup, then uninstall the old entry in Installed apps.
- About no longer says "Not installed" for a copy that the current setup installed.
- Parts of .NET that only serve a debugger or a crash dump: the installed folder is a few MB smaller.

## 1.2.0 (2026-12-17)

### Added
- World clock: find any place by city, region or country name (English, Turkish, Arabic, any accent or case); places outside the built-in list of 34,000 cities are looked up through Open-Meteo. Choose, reorder and remove the cities in the clock card or in Settings, and pick any city as the second clock. Cities whose new clock rules Windows does not have yet (Vancouver, Almaty, Casablanca and others) show the right time.
- Theme Studio with live preview, undo and a contrast check; 8 new themes.
- New GoldenGate style icons for the Start, All apps and Notifications buttons, and a picker in Settings, Dock extras to choose others (drawn, any pack icon or your own picture).
- Tray icon rules (always, list only, only when it changes) and a search box in the tray card.
- Dock spacers and separators, and running-app mark styles (dot, line, glow, dots per window, none).
- Dock click actions in the code (middle-click and Shift+click open a new window); the Settings rows to choose other actions were removed before release.
- Ramadan mode with the iftar and imsak countdown and the fasting day (opt-in). The own-dua text box was removed before release.
- Choose your own azan file (issue 14).
- `tools/release-gate.ps1`, `tools/perf-probe.ps1`, `tools/add_strings.py`, `tools/subset_fonts.py` for developers.
- Lyrics for songs in every language (local `.lrc` first, then LRCLIB), word-by-word highlight, a one-line lyric on the music card and optionally the island, per-song timing offset, animated line changes, and clickable recent songs. New installs start with lyrics off and ask once. LRCLIB is asked politely (own User-Agent, one request at a time, Retry-After obeyed), answers are kept on the PC (50 MB, "no lyrics" for 24 hours) with a Clear button in Settings, YouTube titles are cleaned before the search, and "Instrumental" is shown for instrumental tracks.
- Recently played songs stay for 30 days, with their covers, on this PC (not in backups), on the music card and the desktop music widget; a click plays a browser song by its video id or a local file directly when known. Found lyrics last 30 days after their last use and work offline. Settings, Lyrics clears both.
- 10 more dock effects, and 20 open and close animation styles in Settings, Dock Extras: genie, zoom, fade, slide, flip, ripple, swirl, fold, accordion, page curl, jelly, black hole, tornado, origami, wave, drop and bounce, venetian blinds, shutter, shatter and old TV.
- Ten player looks for the music card and desktop widget: Card, Vinyl, Cassette, CD, Old radio, Equalizer bars, Wave ring, Gramophone, Reel-to-reel and MP3 player. They take the cover's color, follow the song and stand still when paused.
- Another 11 dock effects, 30 in all: lava lamp, constellations, koi fish, jellyfish, ink in water, neon grid, dandelion seeds, flames, soap film, city at night and paper planes. Settings plays the chosen one under the picker. The effects use far less processor and graphics time, fills the dock up to its rounded ends, shows on a light dock too, and falls downwards on a left or right dock.
- Alt+Tab shows each window with rounded corners and the app name under it.
- Control Center Bluetooth lists paired devices with their battery, searches nearby devices and pairs.
- One appbar helper: maximized windows stop at each display's own dock, and the top bar uses the same code.
- Coffee / Tea time reminder with a daily cup goal ("2/4" on the tile), and a shared daily counter with water.
- Color picker: HEX, RGB, HSL and CSS copy, an optional Alt+Shift+C shortcut, 12 pinned colors, WCAG contrast.
- Voice memo: .m4a through Windows (.wav when that is not possible), pause, time and level on the tile, rename, delete to the Recycle Bin, folder choice.
- Currency: any pair of the bank's currencies, last-updated time, last rates offline, and your own rate for currencies the bank lacks (IQD…).
- Notifications: one-line banner style, quiet mode (Control Center, dock menu, Quick Search, optional Alt+Shift+Q, schedule, automatic in full screen), hide message text, a moon on the island.
- Standby screen with the clock, weather, next prayer, now playing and the lyric line; optional shortcut and optional automatic start when charging and idle.
- Control Center: choose the sound output under the volume slider (every device by name, the current one ticked).
- Clock looks: flip, glass analog, neon, Arabic digits, progress ring, minimal and retro LCD, with color, size, font and shadow.
- First-run choices for new profiles cover starting Dockhaven at sign-in and replacing the Windows taskbar.

### Removed
- The built-in Files app and its preview (Alt+Shift+E, the dock menu items, `--files`). A folder pinned to open in Files now opens in File Explorer.
- The "Azkar and verse" widget. Prayer times, the azan and Ramadan mode stay.
- The "Plugins" dock tile. Plugins stay as Quick Search rows; a `panel` in a plugin file is ignored.

### Changed after testing
- The Start menu's Power button offers Log off, Sleep, Restart and Power off only (Quick Search keeps every command).
- Standby redesigned: time, date and Hijri date over equal cards for weather, next prayer with the time left, and the song with cover, buttons and lyric line; an empty card is hidden. It fits wide, square and portrait screens, and says so when a full-screen app keeps it closed.
- Control Center: Wi-Fi, Bluetooth, power, notifications, quiet mode and Standby are even tiles, and long texts take a second line instead of being cut.
- The compact dock uses the window animation style and speed chosen in Settings (before, it always played Genie at normal speed).
- An open reminder or alarm pop-up is no longer mistaken for a full-screen app (it kept Standby from opening, hid the top bar and silenced notifications).
- Flip clock: a one-digit hour shows a leading 0 (08:55) instead of an empty first card.
- Settings: the Quick Search web keywords box was removed (g, yt and w still work), "Reset settings" moved to About, and the glass quality choice was removed (always Full Glass; solid only with transparency off, high contrast or the battery saver). "Add widgets…" left the dock menu.
- Windows screenshots (Print Screen, Win+Shift+S) now include the dock while live glass is on.
- Programs the GoldenGate pack does not cover get its rounded shape in the dock, Start menu, app grid and Alt+Tab.
- The per-app speaker badge was removed (Abbas: not wanted).
- Refined GoldenGate window controls and app icons, categorized menus and Settings, and removed Stage Mode, Voice Control, Radial Menu and notification replies.
- GoldenGate and GoldenGateDark follow the effective theme across the dock and app surfaces. The full-color app art is deduplicated and includes the Start icon, with Big Sur as a fallback and custom icons taking precedence. Unmatched app artwork uses transparent edges.
- Added a Shutdown widget, Cast and Project shortcuts, paired Bluetooth status, direct weather-city controls, and desktop-widget resizing. Updated dock clocks, brightness dragging, desktop music and lyrics, and glass Settings with a language dropdown and WallpapersWide links. Built-in generated wallpaper scenes were removed.
- The Start menu opens on all apps; Back shows the pinned ones.
- Tests, the self-check and the performance probe run on their own data folder (`DOCKHAVEN_DATA`); before, they overwrote the real settings.

### Lighter
- The dock at rest, with no dock effect, costs less than a third of what it did: its shadow is drawn once instead of with every clock tick, and live glass draws the desktop once and then only looks whether a window came under the dock.
- Live glass shows the real wallpaper and windows behind the dock again, without the colored haze around the icons.
- The CPU / RAM / VRAM rings read video memory from the NVIDIA driver instead of starting a helper program every two seconds.
- On a weak PC (old or no graphics card, under 5 GB of memory, one or two cores) animations run at 30 frames a second and the glass shows the wallpaper only.
- Background work runs in efficiency mode; the whole program does while the PC is locked, the display is off or the battery saver is on.
- Smaller fonts and icon pictures; Windows' "Animation effects" off now stops the dock's animations.

### Changed
- Velopack provides per-user setup and delta updates. The installer includes the .NET runtime, adds Dockhaven and Recovery shortcuts, and keeps settings and data on uninstall. Portable and framework-dependent downloads were retired.
- The Inno bridge remains available through 1.2.x for existing updaters. Per-user Inno installs migrate with their settings, startup and taskbar choices preserved. All-users and legacy portable users receive instructions for switching to the per-user installer.
- The updater verifies the size and SHA-256 of GitHub downloads. Automatic installation starts enabled and waits for file transfers and full-screen apps. Turn off both update switches to disable background checks.
- The version is 1.2.0.
- The USB watcher no longer polls Windows management; the live wallpaper page is suspended while paused; island, hot corners and audio badges pause while the session is locked or the display is off; the azan file is 2 MB smaller.

### Fixed
- Choosing another sound output works (the list failed with "Specified cast is not valid", and the switch called the wrong Windows function).
- One card that goes wrong, or a program in front that refuses access or ends at that very moment, no longer closes the whole dock.
- Live glass stayed off until the next start when the dock started while a reminder was on screen.
- After a second copy was opened by mistake, the dock can start again without its message being closed first.
- The currency card, the cassette and vinyl looks and Standby no longer crash the dock (re-used elements, decimal-comma regions, an empty display pick).
- The dock now holds back its own strip, so a maximized window stops at it; USB plug-in toasts get the Windows device broadcast; a maximized window is no longer taken for a full-screen app; desktops count as on mains for Standby.
- Voice memos: no empty .m4a left behind, a recording that was still starting stops when its widget is hidden, the pulse stops with animations off.
- The test run no longer hangs in `TransferProgressTests` (the transfer list can be pointed at no window in tests).

### Left out
- Event-driven audio badges (they read every 4 seconds) and free-text voice search. See the [release notes](docs/release-1.2.0-notes.md) for other deferred work.

## 1.1.9 (2026-12-16)

### Added
- Hot corners: move the pointer into a screen corner and hold to open the launcher, show the desktop, the overview, Quick Search, the desktops view, the radial menu or lock the PC. Off by default.
- A radial menu (Alt+Shift+R) with up to 8 items of your choice: actions, workspaces or pinned programs.
- A desktops overview that shows every virtual desktop and its windows, and switches desktops.
- Smart dock profiles: named sets of pins, chosen by hand or by display, Wi-Fi name or time of day.
- Per-display auto-hide for the docks on extra displays.
- An audio output switcher in the Control Center.
- A music-tinted dock: the accent follows the cover of the music that is playing.
- A keyboard layout widget, an Azkar widget (Quran text only), a Quick Search strip with the next prayer, and a low battery alert for laptops and Bluetooth devices.
- Dockhaven MCP server (`Dockhaven.exe --mcp`): lets an AI app such as Claude Desktop or Claude Code list apps and workspaces, pin an app, open a workspace or Quick Search. Off by default; every tool is off until switched on; the notification reader always asks. See `docs/MCP.md`.
- Ask AI about the window in front (Alt+Shift+A): you see the exact text, then click Send; your own API key or a local server such as Ollama. Off by default.

- Glass style Lens (off by default): the dock edges bend what is behind them, with colour split, a bright rim and sliders in Settings; Classic glass stays the default.

### Changed
- Restoring a backup no longer brings back MCP or Ask AI settings from the file.

### Left out
- Phone notifications, universal clipboard and Edge Beam (see `docs/adr/0003-phone-bridge.md`), the global menu bar (`docs/wiki/global-menu-spike.md`), icon progress bars and live scores.

## 1.1.8 (2026-12-16)

### Added
- Quick Search and the Start menu search every Windows Settings page, Control Panel item and Windows tool from one catalog, with names in 37 languages.
- Quick Search web keywords (`g`, `yt`, `w` and your own, in Settings, General).
- Lock, sleep, hibernate, sign out, restart, shut down and empty Recycle Bin in Quick Search and the Start menu (restart, shut down, sign out and empty bin ask first).
- Dock icons show the number of Windows notifications an app has waiting.
- Always on top in the dock icon menus.
- Keep awake (30 minutes, 1 or 2 hours, or until turned off; optional screen) in the dock menu and the Control Center.
- End process and drop-on-icon on the extra-display docks.
- Theme by sun (dark at night, light by day), theme files you can import and export, and an accent colour taken from the wallpaper.
- Per-app rules (display, maximize, hide from dock, auto-hide the dock in front), folder stacks, dock groups, a brightness widget and world clocks for any city.
- Copy text from the screen (Quick Search, optional Alt+Shift+T).
- A wallpaper (video, picture or one of ten built-in 3D scenes) for each virtual desktop.
- A toast with the battery level when a Bluetooth device connects; a Control Center you can rearrange, with a Bluetooth devices card.
- Workspaces: save the open windows with their places and open them again with one click from the dock, Start or Quick Search.
- Plugins (declarative JSON, off until you enable each one): extra Quick Search rows and a dock panel. See `docs/PLUGIN_SDK.md`.
- Optional closing animation for windows closed from the dock, and optional modern app icons (34 popular apps and sites).

### Changed
- The live wallpaper switch applies at once; a missing WebView2 runtime is explained on the page.
- Updates work with UAC off or the built-in Administrator (same token, no rights gained), and failed updates say why.

### Removed
- The dock cat and its settings (old settings files still load).

### Security
- Notifications can no longer open `ms-msdt:`, `search-ms:`, `ms-appinstaller:`, remote Office or file links.
- Settings restore writes through a temporary file; two window leaks and the dock closing on a file error are fixed.
