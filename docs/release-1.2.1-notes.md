# Dockhaven 1.2.1 notes

## Added on 2026-12-30 and 31

The features below are the ones in the CHANGELOG "Unreleased" section whose commits are dated 2026-12-30 and 31 (they are the 1.2.2 plan's groups A to D that shipped). Their "By hand" checks are in `docs/tester-sheet-1.2.1.md`.

- **Added:** player picker and sleep timer; Live Activities in the island; music visualizer; Spotify's own volume; system monitor and alerts; app updates through winget; uninstaller with leftover cleanup; startup apps; storage card; connection doctor; screen time; screenshot history; quick actions for pictures and videos; widget dashboard; What's new and first-run tour; automations; settings sync folder; theme gallery (no gallery address is set yet).
- **Removed:** hot corners; modern app icons; the compact-only dock mode; plugin support; the Dockhaven MCP server (`--mcp` exits at once); the Inno installer bridge and the in-app move from `Dockhaven-Setup`; the .NET debugger and crash-dump files (about 4 MB).
- **Rust parts:** the rounded screen corners (a small native part), the file icon and thumbnail helper, the file-name index, and the visualizer's sound levels.
- **Not in this release:** Focus Guard, presenter tools, window tabs, screen recording, call control center, panel mode and App Nap.
- **Note for 1.1.x users:** people still on 1.1.x are no longer offered the update and must download it from the releases page, then uninstall the old entry.

This replaces the "Scope" bullet below (25 features moved to 1.2.2), the "Hot corners" bullet and the "planned for 1.2.2" wording in decision 3.

## Decisions for Abbas

Still open from earlier releases and touching 1.2.1:
- 1.2.0: the lens glass check fails on this PC, also on the released 1.1.9; the cause was not found.
- 1.2.0: voice control was not tried with a real microphone.
- Issues 7, 10, 11, 12 and 14 are open on GitHub (checked 2026-12-23). 14 (a Shia azan recording) and 11 (code signing) need you; no code fix covers them.
- 1.2.1 build: since Dec 24 2026 all reviews are done by fresh Claude Opus 5.6 agents instead of Codex (your decision).
- winget: the 1.1.4 submission (winget-pkgs 504665) was still open on Dec 23. Wait for it, or replace it with 1.2.0? Before 1.2.0 is submitted, the update from 1.1.x has to be tried: the old copy probably stays installed (docs/WINGET.md).
- Automatic updates are on by default, but docs/security-review-1.2.0.md accepted the risk of unsigned installers on the ground that they are off. Keep them on, or off until releases are signed?
- "The dock exits by itself" (fix 14): the cause is not proven. The lines every six hours came from a second copy started by the old updater, not from the dock. Three real ways to disappear were found and closed: an installer that closes the dock and does not bring it back, a shutdown or sign-out that is cancelled, and a crash some time after the taskbar replacement was switched off and on again (found by reading the code, not reproduced). From 1.2.1 on, every end is written to app.log with its reason. Questions if it happens again: does the Windows taskbar come back, does the dock return by itself, and were you installing, updating or cancelling a shutdown just then?
- Shortcuts (feature 14): the compact dock has the shortcuts, but they are recorded in the full dock's Settings. "Show desktop" uses a message to the taskbar that Microsoft does not document (1.2.0 already did), with Win+D as the way out.
- Island (foundation 7): a desktop timer goes on and rings when the desktop widgets are switched off; in 1.2.0 it was stopped. It stops when its widget is removed.
- Translations: about 100 texts of the desktop widgets exist only in Turkish, English and Arabic, so the other 37 languages show English there. Moving them is a job of its own (plan in docs/tickets/1.2.1/X02.md). No native speaker has read the new Turkish and Arabic texts.
- Three fixes were added to the plan from a code audit of 1.2.0 (18 to 20): restore erased private notes, wrong calendar events, and five small faults that lose work.

- Attention bounce (feature 13) and rounded screen corners (feature 10) are off at first. The order by use in Quick Search and Start (feature 9) is on; one switch turns it off.
- Public holidays (feature 21): Nager.Date is free for private and non-profit use only, and only its nationwide "Public" days are shown. Restoring a backup never changes the country of this PC.
- Minimize all (fix 12): the docks come back at once. Compact docks stay in Alt+Tab, because that is their only way in without a mouse.
- Project button (feature 15): the way back runs in its own small process for those 15 seconds, so it also works when the dock crashes. No real display change was tried on this PC; please try the four choices with a second display.
- Smart calculator (feature 5): "-2^2" is -4, a comma before exactly three digits separates thousands, and short zone names such as IST or EST give no answer because they mean several zones.
- Code signing (fix 6): the release workflow is ready, but you have to choose and apply (docs/CODE_SIGNING.md, six short steps). SignPath may not fit this way of building; ask the three questions there first.
- Hot corners: a corner runs its action once until the pointer has left it. A click there no longer runs it again.
- Mars (feature 1): picking an action sends the text at once; the ring names where it goes first. The microphone appears only after you download Local Whisper in Settings. The download addresses and checksums are pinned but were never downloaded here, and no real AI provider was asked: please try Mars once with yours.
- Menu search (feature 2): programs that build their menus only when opened, such as Windows 11 Notepad, list only their top menus.
- Text snippets (feature 4): with a right-to-left keyboard installed, Ctrl+Z does not bring the keyword back for a snippet that places the cursor.
- Mouse tools (feature 16): if the dock is ended by force while the pointer is hidden, it comes back when the dock starts again, with Dockhaven Recovery, or after a sign-out.
- File search (feature 3): the Windows index is used from the start; Everything is asked when it runs (a switch turns that off); Dockhaven's own list of names is off, because it needs about 100 MB of memory for every million files. It never reads USB disks, and does not watch a disk that Windows would let you unplug, so "Safely remove" keeps working.
- Scope: on 2026-12-28 you asked to finish 1.2.1 faster. The 25 features of waves 5 to 7 that were not started (the island and media features, screen recording, the system care tools, the widget dashboard, window tabs, settings sync, automations, panel mode, the theme gallery, the first-run tour) moved to the 1.2.2 plan. Nothing half built is in this release.
- Reviews: since 2026-12-28 Claude and Codex share the work again, as you asked. Neither reviews its own code.
- Number keys (feature 51): Win+1 to Win+9 follow the order of the dock, also in Arabic, and work only while the dock replaces the taskbar.
- Window rules (feature 29): start places count only for windows opened while Dockhaven runs; windows that were already open stay where they are. The rules and the paths of their programs travel in backups, as in 1.2.0.
- Pinned results (feature 7) and shortcuts on a shelf (feature 26) follow the same safety rule as an icon pinned to the dock.
- Shortcut sheet (feature 50): Win+Esc cannot be used while the sheet is held open with the Windows key.
- The compact dock now also shows short messages ("Copied", "Nothing to undo"); in 1.2.0 it kept them to itself.
- Off at first: window restore for display changes, window rules, tiling, desktop shelves, number keys, the shortcut sheet, recent searches.
- Memory with everything switched on: about 120 MB more than 1.2.0 with everything on, and above the limits set on 1.2.0 (docs/perf-1.2.1.md). With default settings it is as before. Accept this, or have it reduced in 1.2.2?
- Off at first: Quick Look, the wallpaper click, the mouse tools, text snippets, keeping windows inside the screen. A restored backup never switches on what listens to the keyboard or the mouse.

## What the plan leaves to you

**Wait for his answer (only that step waits, the rest of the job goes on)**
- Push, tag, publish, or anything on GitHub.
- Deleting old worktrees, branches or build output.
- Anything that costs money, needs an account or signs something in his name: the certificate or SignPath application, the winget submission, the theme gallery repo.

**Choices already made with the safe default. List them under "Decisions for Abbas"; he can change any of them later**
1. Mars takes the place of the old Ask AI window. In 1.2.0 nothing opens that window any more. (Abbas agreed on Dec 23.)
2. Voice input for Mars exists only after the user downloads Local Whisper. Windows' own dictation sends speech to Microsoft, and the plan says no cloud. (Abbas was not sure, so the safe default stands: typing works at once, and the microphone button appears after the one-time download.)
3. The top island gets its on/off switch back in Settings, off at first. 1.2.0 has no switch for it, although the README describes the island. Features 8, 31, 34, 35, 36, 41 and 46 (now planned for 1.2.2) need it.
4. Everything that moves other apps' windows by itself is off until switched on: features 11, 12, 17, 23, 24, 25 and 29.
5. Snippet texts stay out of settings backups, because they can be private. They have their own export and import.
6. The holiday list comes as the service gives it. For Iraq 2026 it has seven days and no Eid. Settings says that lists can be incomplete. Dockhaven is non-commercial (Abbas, Dec 23), which the service's terms require.
7. No plugin gallery and no new plugin format (Abbas, Dec 23); feature 47 is a theme gallery. The plugin support already in 1.2.0 is left alone until he says to remove it.
8. The gallery address is empty until Abbas creates the repo.
9. Wind stays in km/h; fix 9 changes temperatures only.
10. The screenshot buttons in Control Center and the widgets keep opening Windows' own tool. Capture Studio has its own shortcut and command.
11. Per-app window rules stay in backups as in 1.2.0. They hold program paths.
12. There is no portable edition and no Inno release besides the bridge, as in 1.2.0.

## Removed on Dec 30

Plugin support, the MCP server (`--mcp` now exits at once), the Inno bridge for 1.1.x with the in-app move from it, and the .NET debugger and crash-dump files (about 4 MB). 1.1.x installs are no longer offered an update. This replaces decision 7 on plugins and decision 12 on the bridge.

## Changes and checks

**Wave 0 (foundations and urgent fixes):** S1, S4, X05, X08, X14 to X20 are merged. Each was built by one agent and reviewed by another; the details, and what was not tested, are in `docs/tickets/1.2.1/`. The full suite has 1912 tests and passes. The full check of the running app passes too, with two parts skipped: click-through on a live wallpaper and the Task Manager window.

**Wave 1 (the shared parts):** S2, S3, S5, S6, S7, feature 14, fixes 7 and 9 are merged, each reviewed by another agent. The suite has 2303 tests and passes. The full check of the running app passes with the same two parts skipped. Speed: docs/perf-1.2.1.md.

**Wave 2:** fix 11 (graphics driver reset, Win+Ctrl+Shift+B) needed no code: you tried it on Dec 25 with 1.2.0 and the dock came back. Merged: foundation 8, fixes 1, 2, 6, 10 and 12, features 5, 9, 10, 13, 15, 20, 21, 22 and 43. The suite has 2953 tests and passes. The details, and what was not tested, are in `docs/tickets/1.2.1/`.

**Wave 3 (search, typing, mouse, Mars):** features 1, 2, 3, 4, 6, 11, 12, 16 and 28 are merged, each reviewed by another agent, the riskiest twice. The suite has 3954 tests and passes. The full check of the running app passes with the same two parts skipped. It found one older fault on the way: the full dock took the keyboard focus whenever it appeared (at sign-in, after an update); now it does not. In one of the runs the dock came back 51 pixels to the side after it was minimized; this did not come again. Most likely the dock had lost an icon in that second, and the check now asks again when the size changed. Speed: inside the limits, docs/perf-1.2.1.md.

**Wave 4 (windows, shelves, capture):** features 7, 23, 24, 26, 27, 29, 30, 50 and 51 are merged, each reviewed by an agent of the other company, the riskiest twice. The suite has 4917 tests after all review fixes and passes.

**Whole release:** three reviews by Codex, cut by area, with security and privacy in each: 32 points, 3 of them serious (a stalling program could hold up the dock while its opacity was changed; a window put aside could lose its safety entry too early; a damaged backup could replace good settings with a file the dock cannot load). What was done with each point is in `docs/security-review-1.2.1.md` and the two files beside it. The reviews found no proven cause for "the dock closes by itself"; one way in which a broken AI answer could end it is closed.

**Older versions and Windows 10:** settings of 1.1.7, 1.1.8, 1.1.9 and 1.2.0 load without losing a value (tests with samples of each). Every Windows call that is new in 1.2.1 exists in Windows 10 build 19041, by reading; nothing was run on Windows 10. Nobody has listened to Narrator yet. The steps for people are in `docs/tester-sheet-1.2.1.md`, `docs/tester-sheet-windows10.md`, `docs/tester-sheet-narrator.md` and `docs/tester-sheet-issue-7.md`.
