# Wiki log

- 2026-12-15: wiki created in Phase 0 of 1.1.8.
- 2026-12-15: added quick-search-and-settings-catalog page (Fix C).
- 2026-12-15: Fix B: wallpaper switch commits at once; WebView2 runtime probe + note (LiveWallpaper.RuntimeVersion).
- 2026-12-15: Fix A: typed handoff failures + messages; updater page added.
- 2026-12-15: Phase 1B: NotificationLinkPolicy, restore write, leaks fixed; see docs/security-review-1.1.8.md.
- 2026-12-15: Phase 2: SystemCommands, WebSearchKeywords, KeepAwake, AlwaysOnTop, ProcessTermination, notification counts; CHANGELOG.md created.
- 2026-12-15: Phase 3: sun theme, theme files, rules, groups, stacks, scenes, Control Center layout, modern icons; see release notes.
- 2026-12-15: Phase 4: Workspaces and the declarative plugin SDK; final security pass added to docs/security-review-1.1.8.md.
- 2026-12-16: Phase 3: MCP server, Ask AI; phone bridge and global menu left out (ADR 0003, global-menu-spike).
- 2026-12-17: 1.2.0 features added; page stage-voice-and-layout.md.
- 2026-12-17: Phase 1 lean finished: live glass skips unchanged screens, EcoQoS, framework-dependent installer (11 MB); see docs/perf-1.2.0.md.
- 2026-12-18: GoldenGate icon pack added as the primary macOS-style pack (46 programs, 32/48/64/128 px renditions and 256 px for 12 flagship apps) with Big Sur as fallback; `MacIconPack.Find(path, pixels)` picks the nearest size and feeds the dock, Start menu, app grid, widgets, notification icons and Alt-Tab overlay; GPL-3.0 credit in THIRD_PARTY_NOTICES.md and docs/GOLDENGATE-LICENSE.txt.
- 2026-12-18: 1.2.0 wrap-up: macOS Big Sur icon pack is the default (Services/MacIconPack.cs, Checks.Icons.cs); the Start arrow-selection check waits for the live region instead of 100 ms; perf probe takes the quickest of 3 cold starts and allows wider limits on working set and object counts (tray icons, paging); see docs/perf-1.2.0.md.
- 2026-12-20: big batch on release/1.2.0 (appbar helper, lyrics for every language, Alt+Tab faces, Bluetooth list, GoldenGate masking, window and dock animations, Coffee/Tea reminder, color picker, voice memo m4a, currency own rates, quiet mode and banner styles, Standby, clock looks, updater for all users); page dock-extras-1-2-0.md.
- 2026-12-20: Weblate prep (branch `weblate-prep`): Turkish and Arabic moved to `Assets/Lang/tr.json` and `ar.json`, plural keys renamed to `Name_one`, `tools/en_keys.json` is the one English base with a test, direction from `LanguageInfo.Rtl`; see localization.md.
- 2026-12-21: Merged the Weblate layout into 1.2.0. Ported the release's text changes and updated `tools/add_strings.py` for the new layout.
- 2026-12-21: lyrics follow-up (branch of the lyrics area): LRCLIB client with cache, title cleanup, one consent flow, review fixes; see docs/lyrics-notes.md.
- 2026-12-21: fixes-security batch: recent apps and every dock launch go through ShortcutPolicy; backup export scrubs private data in all four files and import clears the recording folder and calendar link; one network-path test (`ShortcutPolicy.IsNetworkPath`); declined update prompt remembered; one banner plan for both docks; release gate fails on stale or narrow checks; docs corrected for removed features.
