# Test sheet: Dockhaven 1.2.1 on Windows 10

**Nothing in Dockhaven 1.2.1 has been verified on Windows 10.** Every item below is "not verified on Windows 10". What the sheet calls expected comes from reading the code and Microsoft's documentation, not from a run.

The oldest Windows 10 that Dockhaven is built for is version 2004 (build 19041), 64-bit.

This sheet is about Windows 10 only. The general checks of the release, with the clean-PC install and update steps, are in `tester-sheet-1.2.1.md`; its section 6 lists three Windows 10 points (capture exclusion, file preview, the administrator prompt): try those too.

## Before you start

1. Press Win+R, type `winver`, press Enter. Write down the version and build.
2. Write down your displays (how many, their scaling) and your Windows language.
3. If you already use Dockhaven, make a backup in Settings first.
4. Install Dockhaven 1.2.1 with its installer.
5. For each line write **works**, **fails** (say what you did and what you saw, a screenshot helps) or **skipped**.
6. Most features are off at first. Switch each one on in Settings, try it, then switch it off and check that it stops.

If Dockhaven closes by itself or hangs, say what you did last. The problem report (Settings, About) helps. Read it before you send it.

## Known differences from Windows 11 (expected, not faults)

- The Settings window and Dockhaven's dialogs are solid: no see-through system backdrop.
- Windows are not given rounded corners or a system edge.
- Quick Search does not offer the Windows pages "Volume mixer" and "Text input", which Windows 10 does not have.

## Glass and drawing (look closely, not tried on Windows 10)

- With live dock glass on, look at the corners of the dock, the Start menu, the side panels, notification banners, the USB message and the Mars box. A blurred square corner outside a rounded card is a fault to report.
- Look for empty boxes in place of icons or symbols.
- Dock, menus and Settings at 100%, 150% and 200% scaling.

## Install and basics

- Install, first start: you are asked once about starting at sign-in and replacing the taskbar.
- Dock: open an app, pin, unpin, drag to reorder, right-click menu, auto-hide, a maximized window stops at the dock.
- Taskbar replacement on and off: tray icons answer clicks, the Windows taskbar comes back.
- Start menu, app screen, Alt+Tab, window previews over dock icons.
- Win+M and Win+D: the dock and widgets stay or come straight back.
- Back up, change something, restore.
- Uninstall (last of all): choose to keep or delete your data; the taskbar is back.

## Capture exclusion and the administrator prompt

- With rounded screen corners on, take a screenshot with Win+Shift+S: the corners must not be in it.
- File preview (Space on a file) draws and closes correctly.
- Where Dockhaven asks for administrator rights, the Windows prompt appears and cancelling it changes nothing.

## Cards, widgets and looks

- Control Center: volume, per-app volume, Wi-Fi, Bluetooth (list, battery, pair), the screenshot and Windows settings buttons.
- Project button: PC screen only, duplicate, extend, second screen only. Do not press Keep once: the old setup must come back after 15 seconds.
- Battery card: battery health.
- Music card, lyrics, recent songs, player looks, dock effects and open/close animations.
- Desktop widgets, desktop notes, clipboard history, to-dos, voice memo, color picker, reminders.
- World clock, weather in Celsius and Fahrenheit, calendar with an online calendar link, public holidays.
- Prayer times and the azan, Ramadan mode.
- Themes, custom icons (also a `.icns` file), rounded screen corners (Settings, Appearance).
- Live activities in the island: focus timer and countdown cards; Alt+Shift+D, then I.
- Quick Note corner: the hot corner lifts a note tile.
- Live wallpaper: starts, pauses behind a full-screen app, survives sleep.

## Quick Search

- Apps, files (with and without Everything), Windows settings, actions, clipboard; Ctrl+1 to Ctrl+4.
- Calculator: sums, units, currencies, the time in another city, days between dates, percentages.
- Menu search: type `>` while an app with menus is in front.
- Pinned results (Alt+1 to Alt+9), recent searches, dragging a file out, ordering by use.

## Keyboard and mouse

- Record a shortcut of your own; record one that Windows already uses and read the message.
- Shortcut sheet: hold the Windows key or right Ctrl.
- Win+1 to Win+9 while the dock replaces the taskbar, also with Shift.
- Text snippets: type a keyword in Notepad and a browser; nothing must expand in a password field; Ctrl+Z.
- Mouse tools: shake, Ctrl twice, hide pointer while typing, click ring, middle, back and forward buttons. Close Dockhaven and check that the pointer is your own again.
- Quick Look: Space on a file in File Explorer and on the desktop.

## Windows

- Window commands: halves, thirds, centre, almost maximize, next display, restore, maximize all, minimize others.
- Keep windows inside the screen: drop a window under the dock; snap a window left (it must not move).
- Click the wallpaper to show the desktop, then click again.
- Put windows back after a display change: unplug and plug a display, sleep and wake.
- Picture in picture: a window and a part of one, opacity, click-through.
- Rules for each app: first position, transparency, always on top.
- Attention bounce: an app that flashes its taskbar button.
- Tiling, if Settings, Windows has it: switch it on for one display, try each layout, move and resize by keyboard, pause it, switch it off (every window returns to where it was). Dialogs and full-screen apps must be left alone.

## Desktop Shelves (Settings, Tools)

- New shelf, drop shortcuts on it, roll it up, move it, show a folder in it.
- Drag a file into a folder view: you are asked; your original stays.
- Reach the shelves with the shortcut you record or the dock menu; Tab, arrows, Esc.
- Restart Dockhaven and check the shelves are where you left them.

## Capture Studio (from Quick Search or Start)

- Capture an area, a window and the screen, also on a second display with other scaling.
- Arrow, text (also Arabic), step, highlight, blur, cover. Save and open the file: what you blurred or covered must be unreadable.
- Copy, save, choose a folder, pin, move and close pins.
- Scrolling capture in a browser, in File Explorer and on a page that does not scroll; Esc stops it.
- There must be no coloured border and no flash of Dockhaven's own windows in the picture.

## Mars and text reading

- Ctrl+Alt+Space on selected text, with your AI provider.
- Read text from the screen, in each language you have installed in Windows.

## Battery and quiet states

- With battery saver on, then with the screen locked and unlocked: the dock keeps working.
- Leave Dockhaven running for a day with sleep in between.
