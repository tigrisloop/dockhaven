# Tester sheet for Dockhaven 1.2.1

These checks were not run while the release was built. Work through the groups in order: the clean-PC checks come first because they can change Windows itself.

Narrator, Windows 10 and the display checks have their own sheets: `docs/tester-sheet-narrator.md`, `docs/tester-sheet-windows10.md` and `docs/tester-sheet-issue-7.md` (displays). This sheet does not repeat them: the Windows 10 group is taken out, and the Narrator checks are only referred to.

For each item, write down what you saw. Where an item says "Expected: the Accept line of ticket FXX", the expected result is the Accept line of that ticket in `docs/tickets/1.2.1/` (F23, F26 and F30 are on their own branches). Where the expected result is given in the item, use that. If the result differs, note the Windows version, the display setup and the steps you took.

## 1. Clean PC: install, update, uninstall

Only do these on a virtual machine or a spare PC, never on the PC you use every day. Take a snapshot before you change profiles or installer versions. The steps follow `docs/velopack-notes.md`.

1. **Fresh install.** Run `tigrisloop.Dockhaven-win-Setup.exe` with the default folder. Expected: no UAC prompt. On the first start Dockhaven asks whether to start with Windows and whether to replace the taskbar. Each answer takes effect at once.
2. **Start menu and pin.** Expected: "Dockhaven" and "Dockhaven Recovery (restore the Windows taskbar)" are in Start. Pin Dockhaven and open it from the pin; Windows groups it under one icon.
3. **Startup.** Turn on start with Windows and restart. Expected: the dock starts. `reg query HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v Dockhaven` shows the root `Dockhaven.exe`.
4. **Update from 1.2.0 with saved settings.** Install 1.2.0, save a visible setting, then update to 1.2.1. Expected: no first-run question; the saved setting stays; the version after the restart is 1.2.1; the `settings.json` hash is the same before and after.
5. **Local update with the live screen (QA build only).** Build the local test feed as `docs/velopack-notes.md` describes. It uses the real package name, so use a disposable VM only. Expected: Settings > About > Check for updates shows progress, then version 9.91.1 after the restart.
6. **From 1.1.9, one user (by hand).** Install 1.1.9 for the current user, set a custom layout, turn on startup and replace the taskbar. Record the `settings.json` hash. Exit Dockhaven, run the new setup, then uninstall the old entry in Installed apps and choose No if it asks about your data. Turn on start with Windows again. Expected: 1.1.9 is offered no update; one Dockhaven entry in Installed apps; the same hash; the startup entry shows the root `Dockhaven.exe`.
7. **From 1.1.8, one user.** Repeat step 6 from a 1.1.8 install.
8. **From 1.1.x, all users.** Install 1.1.9 with `/ALLUSERS` as an administrator, sign in to the test account and follow step 6. Expected: the same; Windows asks for an administrator to remove the old entry.
9. **A 1.2.0 `Dockhaven-Setup` copy that never moved.** Install 1.2.0 with `/ALLUSERS` and decline its notice, then install the new setup and exit the new copy. In the old 1.2.0, check for updates and accept. Expected: 1.2.0 closes and 1.2.1 starts, with no failure message. Then remove the old entry and turn on start with Windows.
10. **Old portable copy.** With a 1.1.x portable folder, exit it and run the new setup. Expected: the settings are there; the portable folder is untouched.
11. **Restore a backup from 1.1.x.** On a clean profile, restore a backup made by 1.1.x. Expected: the settings come back and the restore message appears. Also try a restore under another Windows account or on another PC (X18).
12. **First-run question after an update.** Update from 1.2.0 with saved settings and an unanswered question. Expected: the question does not appear again. Check that a Turkish or Arabic first-run question reads correctly (X16).
13. **Uninstall.** Turn on startup and replace the taskbar, then uninstall from Installed apps. Expected: the Windows taskbar comes back; the startup entry and both Start shortcuts are gone; the `settings.json` hash still matches.
14. **Sign-out and shutdown.** With the dock running and a recording open, sign out, then shut down with one shutdown cancelled. Expected: the Accept line of ticket X14 (docs/tickets/1.2.1/X14.md).
15. **Release files.** In the release output, look for `tigrisloop.Dockhaven-win-Setup.exe`, `releases.win.json` and a full `.nupkg`. Expected: no `Portable.zip` file anywhere.
16. **SmartScreen.** Download the setup from GitHub in the VM and open it. Note the exact warning Windows shows (the installer is not signed yet).
17. **Winget.** Install and update from the 1.1.x versions in a disposable profile (X05). Do not submit anything. Expected: no second copy is left behind; if one is, note it.
18. **First-run tour and What's new (53).** On a fresh profile, start Dockhaven once; the tour is short and skippable. Right after a real Velopack update and when Windows starts Dockhaven at sign-in, check that What's new shows once and can be reopened from About and Settings.
19. **Uninstaller leftovers (39).** Uninstall a real app whose uninstaller starts a second process and ends at once. Expected: a list with confidence levels; a registry backup is made first; files go to the Recycle Bin; nothing is ticked for you.
20. **App updates (38).** On a PC where winget was never used, run update all. Expected: progress is shown; stop after the current app finishes; an app's terms are shown before you accept; the optional weekly check only tells you.

## 2. This PC alone (normal account, one display)

Do not change Windows settings for these tests except where a step says to.

1. **Mars (AI on selected text).** Check whether Ctrl+Alt+Space, C, V and F are free. Select text, use Mars, and check the ring and the offer box. Expected: the chat window takes focus, closes on Esc and can be dragged (F01). Try one real AI provider, and the streaming with Ollama and LM Studio. Speed of Whisper and the Arabic and Turkish voices (F01).
2. **Shortcut recording.** Record a shortcut on Turkish and Arabic keyboard layouts. Check each row (F14). Narrator checks are in `docs/tester-sheet-narrator.md`.
3. **Quick Search commands.** Open a window from Quick Search in Notepad, Paint, File Explorer, Word and Excel, and in an app that ignores a bare close command, such as After Effects. Expected: the program comes to the front before the command runs (F02). Also open Quick Search from the dock tile instead of the shortcut.
4. **Text snippets.** Type a snippet keyword in browsers, Electron apps, a password manager, a terminal, Word and Outlook. Check Ctrl+Z in Notepad, Word and a browser (F04). Expected: the snippet expands. Try on Arabic and Turkish layouts too.
5. **Drop onto apps.** Drag a file onto File Explorer and other apps. Check Alt+digit on Arabic and Turkish layouts (F07).
6. **Windows put aside.** Snap and maximize windows, then click the empty wallpaper. Expected: each window comes back in its exact place (F11, Accept). Also check Win+D, the dock's desktop buttons, Alt+Tab, Start and the taskbar while windows are aside. Check a Windows 11 slideshow and a slow PC for smoothness.
7. **Snapping.** Use Win+arrows and Snap layouts; check an app that moves itself back (F12).
8. **Taskbar flashes.** Make a window flash, for example a chat app. Check whether flashes still arrive while Dockhaven replaces the taskbar, and try browsers, Electron apps and Store apps (F13).
9. **Pointer.** Try your own pointer themes and the large-pointer setting; shake the pointer while drawing; try a mouse with its own driver (F16). Type a command that needs administrator rights and press Enter with "hide while typing" on.
10. **Left-handed mouse.** Swap the mouse buttons in Windows and check the dock's buttons. Expected: the first button acts as the left button (F11). Set the buttons back afterwards.
11. **New note.** Check the focus and flicker of the tile and of the new note. Expected: no window of the dock appears unexpectedly (F20).
12. **Holidays.** Check the public holidays with the keyboard and mouse, and the tooltips (F21).
13. **Apple icons.** Open real .icns files, including old ones, in the pickers and the dock (F22).
14. **File preview.** Use several tabs, rename, and use the address and search boxes (F28).
15. **Common apps.** Try browsers, Office, Electron apps, UWP apps, consoles and games with opacity and "on top". Note which apps refuse or draw badly (F29).
16. **Shortcut sheet (F50).** Hold the Windows key in remote desktop, with sticky keys on, and in games (F50). Expected: the sheet appears without taking the keyboard, and Start does not open after release.
17. **Number keys (F51).** Press Win+digit with Explorer's hidden taskbar, and check the behaviour (F51).
18. **Music card.** Use the volume keys and the mouse wheel over the music card, with the card on and off. Touchpad-scroll over the recent songs and the lyrics, also in Arabic (S2).
19. **Island.** Check its place on screen, hiding under a full-screen app, Alt+Shift+D then I, Tab, Esc, Alt+F4 with focus going back, and a countdown across sleep (S7).
20. **Arabic and Turkish screens.** Check that the new texts fit (X02). A native speaker should read the new Turkish and Arabic texts.
21. **Tray icons.** Left-click and right-click a tray icon, and check the overflow card. Run the probe script in `docs/tickets/1.2.1/X07.md`; check a Tauri app (X07). Check a password manager that marks what it copies (X08).
22. **Region and widgets.** Change the Windows region to US while the dock runs; check the dock, desktop widgets, Standby and Quick Search, and the Turkish renders (X09).
23. **Idle cost.** Leave the dock idle and check its CPU and memory (X10).
24. **Minimize all.** Use Win+M, the taskbar's minimize-all command, and a screenshot tool that minimizes everything (X12). Check the docks with auto-hide and full screen.
25. **Online calendar.** Connect Google, Outlook or iCloud, and check the refresh over the network, the clock card and the desktop calendar (X19).
26. **Microphone and phone.** Record a note and save it at exit and at sign-out. Send a long transfer from a phone over Wi-Fi. End a process in File Explorer, a terminal and a multi-process app (X20).
27. **Screenshots.** Check that screenshots and recordings show the rounded corners (F10). Click close buttons under a rounded corner.
28. **Video windows.** Check minimized, elevated and protected video windows, and clicks that pass through to another program (F27).
29. **Backup restore.** Restore a backup with the dock running. Expected: the dock restarts itself. Check the Restore button, a refused restart, the message after a failed start, and the message when `settings.json` is held by another program (X17, X18).
30. **Screen capture (F30).** Open the capture editor from Quick Search and from a shortcut you record. Try an area, a window, the whole screen and a scrolling page; check Esc, dragging, Tab between windows, "Copy text from the screen", the marks, and blur or cover for private details. Check scrolling in browsers, Office and Explorer, a maximized window above the dock, the see-through margins of the window picker near the dock and the island, and the question on closing (also from the taskbar). Exit Dockhaven with an editor open. Check speed and memory with 4K captures, and HDR displays and protected video by hand.
31. **Desktop shelves (F26).** Make a shelf with a shortcut and a folder view, roll it up and move it. Check the focus from the shortcut and from the dock menu, Esc going back, the menus by keyboard, and the menus and dialogs opened from a shelf. Check drag and drop from and to real programs, snapping between shelves, Show desktop, an Explorer restart and Win+M while shelves are shown. Check a folder inside OneDrive with an online-only file, a folder on a network drive that goes away, and the lock, display off and a full-screen app. Export and restore a backup from Settings with the restart, and carry it to a second PC.
32. **Tiling (F23).** Turn tiling on for one display in Settings, pick a layout and gap. Check the shortcuts (pause with Ctrl+Alt+Shift+P, focus, swap, resize, float, tile again), the FancyZones warning with FancyZones running, a work area change, the float rule on a real app, and exit. Check apps with minimum or fixed sizes, a window that was maximized before tiling, and Win+arrow and Win+Shift+arrow (Windows may still call a tiled window snapped). Check unplug and return of a display, sleep, lock, dragging, and a process that exits or crashes. Turning tiling off must put every window back.
33. **Player picker and sleep timer (35).** Test Bluetooth headset buttons and two players in one browser. Expected: the media keys and the island control the chosen player; the sleep timer fades out and pauses.
34. **Live Activities (46).** Test unfinished file names in each browser, and three cards above a maximized app. Expected: the island shows music and file transfers, plus downloads and Claude Code only when switched on; at most three cards show.
35. **Music visualizer (36).** Test Bluetooth switching and apps that take the sound device for themselves. Expected: nothing is captured while the visualizer is hidden or the music is paused; no sound is stored.
36. **Spotify's own volume (18).** Test Spotify open, minimized and in the tray, and the Store version and the normal one. Expected: the music card and island sliders move Spotify's volume.
37. **Screenshot history (32).** Switch it on, then take captures with mixed Arabic and English text. Expected: they are found by their text in Quick Search; apps you excluded are never kept; the clear button removes everything.
38. **Quick actions on pictures and videos (37).** Test animated GIFs, multi-page TIFFs and long videos. Expected: resize, convert, compress and clean work from the file preview; the original stays unless you choose to replace it.
39. **Startup apps (40).** Compare each kind of entry with Task Manager, on Windows 10 too. Expected: the same entries are listed; switching works; nothing is deleted.
40. **Storage card (42).** Test on a full drive and with OneDrive folders. Expected: only the ticked items are deleted, and they go to the Recycle Bin.
41. **Screen time (52).** Test with Store apps, and with a video playing without touching the PC. Expected: time is counted per app for today and the last seven days; limits show a gentle reminder; the data stays on this PC.
42. **Settings sync (45).** Test OneDrive conflict copies and a NAS that is switched off. Expected: when both sides changed, Dockhaven asks which to keep; notes, keys and private paths stay on each PC.
43. **Theme gallery (47).** Not testable yet: no gallery address is set in this release. Test after the index exists: install, update and remove a theme; a damaged download is refused; Keep and Undo work.

## 3. Administrator rights

1. **Elevated window in front.** Put an administrator program in front and press the dock's keys and the Windows key (S2, F50, F51).
2. **Run as administrator.** Open Dockhaven with Run as administrator and check for updates. Expected: it asks you to reopen without administrator rights (velopack-notes step 8). Reopen normally and check Task Manager's Elevated column.
3. **Everything as administrator.** Run Everything as administrator while the dock is not elevated (F03).
4. **Elevated program in front of the dock.** Check window snapping and the Windows-key sheet with a really elevated program (F02, F50).
5. **Windows prompt.** Start a command that needs administrator rights and check the real dialog on screen, and its keyboard use with Narrator (S8).
6. **Non-administrator account.** Use an account that is not an administrator and type another account's password at the prompt (S8).
7. **Winget updates with an elevated app (38).** Update an app that asks for administrator rights. Expected: Windows asks for approval, and Dockhaven reports the result.
8. **Startup entries for the whole PC (40).** Switch an entry that applies to every user. Expected: Windows asks for administrator approval.

## 4. A second display

1. **Two displays with different scaling.** Move windows between displays and check the dock on each. Check Store apps, Electron apps and windows with a fixed size (F06, F11, F12).
2. **Project button.** Try all four modes with a second display, and the way back within 15 seconds (F15).
3. **Several displays.** Check the note, the tile and the focus on each display (F20). Check windows on another display with a different scale (F16, ring).
4. **Docks on other displays.** Check the docks on each display (X11).
5. **Portrait display.** With one display in portrait, check virtual desktops and windows (F23).
6. **Display changes.** Change the scaling, and unplug and replug a display (F24). Expected: the dock returns to its place.
7. **Widget dashboard (19).** Open the dashboard on each display, with mixed scaling. Expected: the widgets fit each display; Esc or a click closes it; the widgets can be reached with the keyboard only.

## 5. A laptop

1. **Battery report.** Open the battery view in the dock. Check the card as a popup and as a dock sheet, the loading and failure texts. A second laptop maker is better (F43).
2. **Dock, undock, sleep and projector.** Dock and undock, put the laptop to sleep, connect a projector, and switch a monitor off (F24).
3. **Projector mode.** Use the Project button with a projector connected (F15).
4. **System monitor (41).** Test a laptop with two graphics chips and check the idle cost. Expected: GPU readings for each chip where Windows gives them; idle CPU stays low.
5. **Automations (48).** Test USB, battery, Wi-Fi and prayer-time triggers on real hardware. Expected: each trigger switches its chosen action; rules that arrive from a backup are off.
6. **Connection doctor (44).** Test a real Wi-Fi and a real cable adapter, a hotel or café portal, and a VPN. Expected: each step reports its result; fixes ask first.

