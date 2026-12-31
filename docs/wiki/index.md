# Dockhaven wiki

Short pages, one per subsystem: what it does, its files, its invariants, known traps, open questions. Read these before the code. Update a page whenever a phase changes its subsystem, and add a line to [log.md](log.md).

Pages are created as each subsystem is touched (see [localization](localization.md) for the UI texts and Weblate prep): updater, live wallpaper, settings and backups, widgets, Control Center, Quick Search, effects, icons, localization, security.

Starting points: [docs/ARCHITECTURE.md](../ARCHITECTURE.md), [docs/ACCESSIBILITY.md](../ACCESSIBILITY.md).

Pages: [lyrics-notes.md](../lyrics-notes.md) (lyrics: LRCLIB client, cache, consent, manual test steps), [dock-extras-1-2-0.md](dock-extras-1-2-0.md) (the 2026-12-20 batch: appbar helper, lyrics, looks, reminders, color picker, recorder, currency, notifications, Standby, clock looks, updates).
Pages: [dock-extras-1-2-0.md](dock-extras-1-2-0.md) (the 2026-12-20 batch: appbar helper, lyrics, looks, reminders, color picker, recorder, currency, notifications, Standby, clock looks, updates).

Page: [calendar-feed.md](calendar-feed.md) (the online calendar feed: parsing, time zones, repeat rules).
Page: [exit-log.md](exit-log.md) (how the dock ends: exit lines, session end, Restart Manager).
Page: [window-events-and-mover.md](window-events-and-mover.md) (the shared window hooks, the window mover, its order and journal).
Page: [mars.md](mars.md) (AI actions on selected text: the ring, the box, the one AI client, the link guard).
Page: [shortcuts.md](shortcuts.md) (global shortcuts: the one table, registration, the record control).
Page: [island.md](island.md) (the top island, its live cards and the one card service).
Page: [input-hooks.md](input-hooks.md) (the one keyboard and mouse hook: how to use it, its rules, traps).
Page: [file-preview.md](file-preview.md) (the file preview window: what it reads, when it asks first).
Page: [smart-calculator.md](smart-calculator.md) (Quick Search sums, units, currencies, city times and dates; the daily rate table).
Page: [settings-and-backups.md](settings-and-backups.md) (backup files, what a restore keeps, unreadable files) and [settings-features.md](settings-features.md) (a feature's place in Settings).
Page: [installer.md](installer.md) (the one setup: build, light/dark wizard, languages, uninstall data choice, what the updater relies on).
Page: [updater.md](updater.md) (how updates are found, checked and installed).
Page: [quick-search-and-settings-catalog.md](quick-search-and-settings-catalog.md) (Quick Search sources, ranking, the settings catalog).
Page: [stage-voice-and-layout.md](stage-voice-and-layout.md) (stage mode, voice control, the layout kit).
Page: [workspaces.md](workspaces.md) (saved workspaces).
Page: [global-menu-spike.md](global-menu-spike.md) (what was tried for a global menu bar).
Page: [elevated-tool.md](elevated-tool.md) (the one way to start reg, schtasks or pnputil as administrator).
Page: [ui-watchdog.md](ui-watchdog.md) (how a hang of the window thread is noted).
Page: [screen-corners.md](screen-corners.md) (rounded corners on every display).
Page: [holidays.md](holidays.md) (public holidays on both calendars).
Page: [display-mode.md](display-mode.md) (the Project button, the way back and its own process).
Page: [quick-look.md](quick-look.md) (Space in Explorer or on the desktop: what counts as the file list, tabs, PowerToys Peek).
Page: [mouse-tools.md](mouse-tools.md) (shake or Ctrl twice to find the pointer, hide it while typing, click rings, the spare mouse buttons).
Page: [text-snippets.md](text-snippets.md) (text snippets: keywords that expand in any app, the hook, what is skipped).
Page: [battery-health.md](battery-health.md) (battery health from powercfg: parsing, privacy of the report, maker tips).
Page: [picture-in-picture.md](picture-in-picture.md) (a small live copy of any window: thumbnail, crop, click-through, places).
Page: [shortcut-sheet.md](shortcut-sheet.md) (a held key shows the shortcuts: which keys are kept from Windows, and when).
- [Desktop shelves](desktop-shelves.md): boxes on the desktop for shortcuts and folder views, their window, layout file, watchers and drop rules (feature 26)
- [Screen capture](screen-capture.md): the picker shared with screen text and picture in picture, the editor and its marks, scrolling capture, what never leaves the PC (feature 30)
Page: [number-keys.md](number-keys.md) (Win+1 to Win+9 open dock items while the dock replaces the taskbar).
[Size and runtime weight](../size-and-weight.md) covers package measurements, asset verification, publish trade-offs and the manual performance checks.
Page: [app-updates.md](app-updates.md) (updates for your apps through winget: what runs, what is passed on, the weekly check).
Page: [player-and-sleep-timer.md](player-and-sleep-timer.md) (choosing the player the island and media keys control; the sleep timer and its volume recovery).
Page: [storage.md](storage.md) (the Storage window: what is scanned, what may be deleted, the Recycle Bin).
Page: [uninstaller.md](uninstaller.md) (installed programs, their uninstallers, leftover scan and the rules for what may be removed).
Page: [screen-time.md](screen-time.md) (per-app use and daily limits: what is stored, when counting stops).
Page: [visualizer.md](visualizer.md) (the island music visualizer: when it captures, the Rust loopback code).
Page: [shell-helper.md](shell-helper.md) (the Rust process that loads file icons and thumbnails: protocol, timeouts, failures).
Page: [media-actions.md](media-actions.md) (resize, convert, compress and trim pictures and videos; what replace does).
Page: [connection-doctor.md](connection-doctor.md) (the step-by-step internet check, its verdicts and the two fixes).
Page: [startup-apps.md](startup-apps.md) (what starts with Windows: the sources, how an entry is switched off and put back).
Page: [system-monitor.md](system-monitor.md) (the shared sampler, the readings, the alerts and what they cost).
Page: [theme-gallery.md](theme-gallery.md) (the gallery: index, download checks, install, update, uninstall).
Page: [desk-dashboard.md](desk-dashboard.md) (the widget dashboard: how it is opened, closed, and what it shares with the desktop widgets).
Page: [automations.md](automations.md) (automations: triggers, actions, what a restore or sync may not switch on).
Page: [whats-new.md](whats-new.md) (What's new after an update and the new-user tour: when each shows).
