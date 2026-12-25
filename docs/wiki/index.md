# Dockhaven wiki

Short pages, one per subsystem: what it does, its files, its invariants, known traps, open questions. Read these before the code. Update a page whenever a phase changes its subsystem, and add a line to [log.md](log.md).

Pages are created as each subsystem is touched (see [localization](localization.md) for the UI texts and Weblate prep): updater, live wallpaper, settings and backups, widgets, Control Center, Quick Search, effects, icons, localization, security.

Starting points: [docs/ARCHITECTURE.md](../ARCHITECTURE.md), [docs/ACCESSIBILITY.md](../ACCESSIBILITY.md).

Pages: [lyrics-notes.md](../lyrics-notes.md) (lyrics: LRCLIB client, cache, consent, manual test steps), [dock-extras-1-2-0.md](dock-extras-1-2-0.md) (the 2026-12-20 batch: appbar helper, lyrics, looks, reminders, color picker, recorder, currency, notifications, Standby, clock looks, updates).
Pages: [dock-extras-1-2-0.md](dock-extras-1-2-0.md) (the 2026-12-20 batch: appbar helper, lyrics, looks, reminders, color picker, recorder, currency, notifications, Standby, clock looks, updates).

Page: [calendar-feed.md](calendar-feed.md) (the online calendar feed: parsing, time zones, repeat rules).
Page: [exit-log.md](exit-log.md) (how the dock ends: exit lines, session end, Restart Manager).
Page: [window-events-and-mover.md](window-events-and-mover.md) (the shared window hooks, the window mover, its order and journal).
Page: [shortcuts.md](shortcuts.md) (global shortcuts: the one table, registration, the record control).
Page: [island.md](island.md) (the top island, its live cards and the one card service).
Page: [input-hooks.md](input-hooks.md) (the one keyboard and mouse hook: how to use it, its rules, traps).
Page: [file-preview.md](file-preview.md) (the file preview window: what it reads, when it asks first).
Page: [smart-calculator.md](smart-calculator.md) (Quick Search sums, units, currencies, city times and dates; the daily rate table).
Page: [settings-and-backups.md](settings-and-backups.md) (backup files, what a restore keeps, unreadable files) and [settings-features.md](settings-features.md) (a feature's place in Settings).
Page: [installer.md](installer.md) (the one setup: build, light/dark wizard, languages, uninstall data choice, what the updater relies on).
[Size and runtime weight](../size-and-weight.md) covers package measurements, asset verification, publish trade-offs and the manual performance checks.
